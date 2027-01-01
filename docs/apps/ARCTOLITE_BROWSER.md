<p align="center"><img src="../../docs/github/svg/browser-hero.svg" alt="Arctolite Browser" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteBrowser.png" alt="Arctolite Browser icon" width="128">

# Arctolite Browser

**The web like Safari on the iPhone, on any Windows touchscreen.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Browser** is the web the way Safari does it on an iPhone, on any Windows touchscreen: a bar that tucks away to a small address pill as you scroll, real full screen over the taskbar, and tabs as a grid of live pictures. Underneath is Microsoft Edge's engine, so every site works, plus **Chrome and Edge extensions**, a **built-in ad blocker** and **Tampermonkey-style user scripts**. Version 1.3 adds what you reach for every day: **find on page**, a proper **downloads list**, **translate**, **picture in picture**, **tab groups**, **pinned**, **sleeping** and **auto-closing tabs**, **reopen closed tabs** and **pull to refresh**.

---

## ✨ Features

### 📱 Like Safari
- **One row at the top:** Back, Forward and Tabs (with the count), a big address pill (page menu, a ☆ star for favorites, a touch keyboard button, reload), a button for each extension, then Extensions, Share and Bookmarks
- **Scroll down and everything tucks away** except a small address pill; a quick flick up (or the top of the page) brings it back
- **Full screen that covers the taskbar** (the default; F11 or the full screen button, remembered), and videos go truly full screen
- **Swipe** from the edge for back and forward, **pinch** to zoom
- 🆕 **Pull down to reload** at the top of a page, with a glass spinner that follows your finger

### 🗂 Tabs, organised
- 🆕 3.20 **Tab strip** under the address bar, like Chrome and Firefox (the default): favicon, title, a sound button (tap to mute), loading ring and × on each tab; the tab showing glows; pinned tabs are small icon-only tabs at the left; private tabs are tinted and marked. Tabs shrink to a minimum, then the strip scrolls (arrows, the wheel or a finger). Drag to reorder (touch: touch and hold, then drag), middle-click to close, double-click the empty strip for a new tab. Right-click (or touch and hold) a tab: *New tab to the right, Reload, Duplicate, Pin, Mute tab, Mute site, Close, Close other tabs, Close tabs to the right, Reopen closed tab*. Rest the mouse on a tab for a card with its title, site and live picture. Taller on touch PCs. **Settings › Tab layout** switches back to the tab button with the grid; in strip mode the grid button at the strip's end shows every tab
- **Tabs as a grid of live pictures:** tap to open, swipe up (or ×) to close; **Private** tabs keep no history or cookies. 🆕 3.20: the pictures are live — retaken after a page loads or changes in place, as you switch away and when the grid opens, and never another website's (a tab that goes elsewhere shows its icon until the new page is captured)
- 🆕 **Tab groups:** chips across the top of the grid (*Work*, *Holiday*, *Recipes*…); new tabs open in the group you're looking at; *Move to group…* from any tab's menu
- 🆕 **Pinned tabs** stay first, always come back after a restart and are never closed for you
- 🆕 **Sleeping tabs:** tabs you haven't looked at for a while (15 min to 2 hours) are frozen, then unloaded to save memory, and come back when you open them. Tabs playing sound are left alone
- 🆕 **Close tabs automatically** after a day, a week or a month (off by default)
- 🆕 **Reopen closed tabs** with `Ctrl+Shift+T` or the *Recently closed* list (25 kept)

### 🔎 Find, download, translate
- 🆕 **Find on page** (`Ctrl+F`): a Safari-style bar with *3 of 17*, previous / next and *Match case*, every match highlighted
- 🆕 **Downloads** (`Ctrl+J`): a button with a progress ring, pause, resume, cancel, open, *Show in folder* and *Download again*; choose the folder, or be asked each time
- **Download card** (3.20): when a download finishes, a small card drops from the downloads button, like Chrome's and Firefox's: the file's icon, name and size, **Open**, **Show in folder** (Arctolite Files when folders open there) and **⋯** (Open with…, Copy, Copy download link, Delete file, Always open files of this type). It goes by itself after about six seconds unless you touch it or hold the mouse over it; with the browser in the background you get a notification instead (tap to open). The list shows speed and time left, has search and *Clear all*, and keeps your last 200 downloads. Files Windows security blocks are shown with the reason; programs never open by themselves. Settings › Downloads: save to, ask where to save, the card on or off, open PDFs in Arctolite Reader, and the types that always open
- 🆕 **Translate** the page into Windows' language or one of 29 others from the page menu, and **Show original** to go back; or select text and choose *Translate selection*
- 🆕 **Picture in picture:** a button appears in the address pill while a video plays, and floats it, even on sites that try to switch PiP off

### 🧩 Chrome and Edge extensions
- **One tap** for AdGuard AdBlocker, **Bitwarden**, Dark Reader, Enhancer for YouTube, **iCloud Passwords**, Tampermonkey or uBlock Origin Lite, or paste any Chrome Web Store / Edge Add-ons link, or pick a `.crx` / `.zip`
- 🆕 **Userscripts (for Tampermonkey):** one tap for AdGuard's official **AdGuard Extra** and **AdGuard Popup Blocker** userscripts. Arctolite adds (or switches on) Tampermonkey first, then opens the script's official link so Tampermonkey shows its own install page — you tap *Install* there. If Tampermonkey doesn't pick the link up, its Utilities page opens with the link copied for *Import from URL*. Chromium only lets Tampermonkey run scripts once its *Allow User Scripts* switch is on, and Edge's engine has no page for that switch; if Arctolite sees the scripts can't run, it says so and offers its own user scripts instead
- Each extension gets **its own button** in the bar for its panel; touch and hold to hide it, open its settings or uninstall it
- 🆕 **Extensions in private tabs:** on by default; turn one off with ··· › *Allow in private tabs*. Private tabs with extensions use a throwaway profile that is wiped and deleted when the last private tab closes, so the extensions' private-tab data (a Bitwarden sign-in, say) doesn't outlive the session
- 🆕 **Password managers:** extension panels size themselves like Chrome's and know which site you're on, so Bitwarden's *Fill* works; its **pop out** opens as a small window; **Ctrl+Shift+L** opens Bitwarden's panel on this site's logins. **iCloud Passwords** needs Apple's iCloud for Windows; Arctolite connects them (Settings › *Let extensions talk to Windows apps*, experimental), and the 🔑 button also opens the iCloud Passwords app with the site's name copied for its search. Arctolite itself never stores or sees your passwords

### 🛡 Built-in ad and tracker blocker
- The lists uBlock Origin and AdGuard use (**EasyList**, **EasyPrivacy**, **Peter Lowe's list**), updated every few days; it hides leftover ad boxes and **fast-forwards YouTube video ads**
- Turn it off for one site from the page menu

### 📜 User scripts
- Open any **.user.js** link (Greasy Fork, OpenUserJS…) to install it; `@match`, `@include`, `@exclude`, `@run-at` and the usual `GM_` functions, including `GM_xmlhttpRequest`

### ↩️ Back to the app you came from
- 🆕 A story opened from **A-News** (3.1) opens in a new tab with a **‹ A-News** pill in the bar; it (or Back on the first page) closes the tab and brings A-News back where you were. Closing the tab hands back to A-News too, instead of showing the launcher

### ⚙️ Settings
The bar's look (Light, Dark or OLED black, or matching Windows) · home page and new tab page · fading scroll bars · Google, Bing, DuckDuckGo or Brave · dark websites · open in full screen · reopen your tabs · 🆕 pull to reload, sleeping tabs, close tabs automatically, downloads folder, translate language · clear browsing data

### ✨ Arctolite AI
- 🆕 In the page menu: **Ask Arctolite AI about this page**, **Summarise page** and **Translate page with Arctolite AI**. Arctolite AI reads the page on your PC and answers with sources


### 🆕 New in Arctolite 3.20: everything you'd expect from Chrome or Firefox
- **A smarter address bar:** suggestions from your history, bookmarks and **open tabs** (*Switch to this tab*), ranked by how often and how recently you visit; sites you visit **complete as you type**; **search shortcuts** (`yt cats`, `w Paris`, `gh`, `maps`, `ddg`…); **Paste and go**; ↑/↓ and Enter, Alt+Enter for a new tab, Shift+Delete forgets a history suggestion. *Search suggestions* from your engine are there too, **off until you turn them on** (Settings › Address bar)
- **Bookmarks bar** (`Ctrl+Shift+B`) with your favorites and folders; the ☆ now asks **which folder**; a **bookmark manager** (`Ctrl+Shift+O`) with folders, search, edit, move and drag to reorder
- **Import** bookmarks and history from **Chrome, Edge, Brave, Vivaldi, Opera or Firefox** on this PC (found automatically), or from any bookmarks **.html** file, and **export** to the HTML file every browser can import
- **History** (`Ctrl+H`) grouped by day with search, delete an entry or every visit to a site, and **Clear browsing data** (`Ctrl+Shift+Del`) with Chrome's time ranges (last hour … all time) and choices (history, cookies, site data, cache, download list, autofill, saved passwords, site settings)
- **Site permissions:** when a site asks for the camera, microphone, location, notifications, clipboard, MIDI and so on, Arctolite asks: *Allow while visiting the site*, *Allow this time* or *Never allow*. The **lock** in the address bar shows whether the connection is secure, the site's permissions, pop-ups, ads, its cookies (*Clear site data*) and zoom; **Site settings** has the defaults and every exception. The microphone stays blocked while it's off in Arctolite's Privacy settings
- **Zoom** with `Ctrl +` / `Ctrl −` / `Ctrl 0` (and Ctrl + wheel), **remembered per site**, with a default zoom in Settings
- **Print** (`Ctrl+P`), **Save page as** (`Ctrl+S`), **View page source** (`Ctrl+U`), **Developer tools** (`F12`, `Ctrl+Shift+I` and **Inspect** in right-click menus, behind one switch in Settings › Advanced), **hard reload** (`Ctrl+Shift+R`), **Esc** stops loading
- **Reader view** (`F9` or the page menu): the article alone, in the browser's look, with A−/A+ text size
- **More windows** (`Ctrl+N`), and **pop-ups** done properly: sign-in and payment pop-ups open in a small window (so the page that opened them keeps working); pop-ups nobody tapped for are **blocked** (allow a site from the lock)
- **On start-up:** continue where you left off, a new tab, the home page or pages of your own; if the browser didn't close properly it offers to **restore your tabs**
- **Autofill and passwords:** *Fill in forms* is on; *Offer to save passwords* is **off by default** — a password manager (Bitwarden or iCloud Passwords, in Extensions) keeps them safer. Passwords the browser saved before still fill in
- All shortcuts: `Ctrl+/`

### 🆕 New in Arctolite 3.1
- **‹ A-News** pill on stories opened from A-News, which takes you back to News and closes the tab
- Closing the window brings Arctolite back (*Settings › General › Show Arctolite when an app closes* in Arctolite)

### New in Arctolite 3.0
- **Built into Arctolite:** Arctolite Browser is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --browser`). There's no separate download any more; your data and settings carry over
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
| `Ctrl+T` | New tab |
| `Ctrl+N` | New window |
| `Ctrl+Shift+N` | New private tab |
| `Ctrl+W` | Close tab |
| `Ctrl+Shift+T` | Reopen the last closed tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Ctrl+L`, `Alt+D`, `F6` | Address bar |
| `Ctrl+K`, `Ctrl+E` | Search from the address bar |
| `Ctrl+Shift+V` (in the address bar) | Paste and go |
| `Alt+Enter` (in the address bar) | Open in a new tab |
| `Ctrl+D` | Bookmark this page (choose its folder) |
| `Ctrl+Shift+B` | Show or hide the bookmarks bar |
| `Ctrl+Shift+O` | Bookmark manager |
| `Ctrl+H` | History |
| `Ctrl+Shift+Del` | Clear browsing data |
| `Ctrl+F` | Find on page |
| `F3` / `Shift+F3` | Next / previous match |
| `Enter` / `Shift+Enter` (in find) | Next / previous match |
| `Ctrl+J` | Downloads |
| `F5`, `Ctrl+R` | Reload |
| `Ctrl+Shift+R`, `Ctrl+F5`, `Shift+F5` | Reload without the cache |
| `Esc` | Stop loading; stop editing the address, close find, leave the tab grid |
| `Ctrl +` / `Ctrl −` / `Ctrl+0` | Zoom in / out / reset (remembered per site) |
| `Ctrl+P` | Print |
| `Ctrl+S` | Save page as |
| `Ctrl+U` | View page source |
| `F9` | Reader view |
| `F12`, `Ctrl+Shift+I`, `Ctrl+Shift+J` | Developer tools (when switched on in Settings) |
| `F11` | Full screen |
| `Alt+←` / `Alt+→` | Back / forward |
| `Alt+Home` | Home page |
| `Ctrl+/` | All keyboard shortcuts |

---|---|
| `Ctrl+T` | New tab |
| `Ctrl+Shift+N` | New private tab |
| `Ctrl+W` | Close tab |
| `Ctrl+Shift+T` | Reopen the last closed tab (3.20: in its old place, and Back still works) |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Ctrl+PgDn` / `Ctrl+PgUp` | Next / previous tab (3.20) |
| `Ctrl+Shift+PgDn` / `Ctrl+Shift+PgUp` | Move the tab right / left (3.20) |
| `Ctrl+1` … `Ctrl+8` / `Ctrl+9` | That tab / the last tab (3.20) |
| `Ctrl+L` | Address bar |
| `Ctrl+D` | Add or remove the bookmark |
| `Ctrl+F` | Find on page |
| `F3` / `Shift+F3` | Next / previous match |
| `Enter` / `Shift+Enter` (in find) | Next / previous match |
| `Ctrl+J` | Downloads |
| `F5` | Reload |
| `F11` | Full screen |
| `Alt+←` / `Alt+→` | Back / forward |
| `Esc` | Stop editing the address, close find, leave the tab grid |

---

## ⬇️ Open it

Arctolite Browser is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home (it's in the dock too), or run `Arctolite.exe --browser`. **No admin rights needed.**

- Settings are saved with Arctolite's in `%LOCALAPPDATA%\ArctoliteLaunch` (web data in its `Browser` folder)
- Windows 11 has the Edge engine built in; Windows 10 needs Microsoft's free **WebView2 Runtime**

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Browser/` and `Services/Browser/`.

---

## 💡 Good to know

- 🆕 **3.20 limits** (what Edge's engine inside an app can't do): no syncing with a Google or Microsoft account, no per-language spell-check choice (the engine follows Windows' languages), no Chrome-style "Translate" bubble (use the page menu's Translate), no tab groups across windows, and **private windows** are private tabs. A second window's tabs come back after a restart only if it's the last window open. Permission prompts from a sign-in pop-up appear in the main window. Drag to reorder bookmarks works with a mouse or pen; with touch, use ··· › Move up / down
- 🆕 **Importing** copies the other browser's files first, so it works while that browser is open (close it for its very latest history). Passwords aren't imported: Chrome and Edge lock them to their own app, so use a password manager's import instead
- 🆕 **Reader view** reads the page as you see it on your PC; on a few sites that forbid added content it opens the article in a tab of its own
- 🆕 The features marked 🆕 are new since Arctolite 2.0. Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described, please [open an issue](../../issues)
- **Coming from Glass Browser?** Its settings move to Arctolite Browser by themselves the first time it starts. A taskbar pin to the old exe needs pinning again (pin Arctolite instead)
- **Translate** uses Google Translate's free web proxy (translate.goog) and translate endpoint: the page is fetched by Google, so pages you're signed in to show their **signed-out** version when translated. Selected text is sent to Google to translate it
- **Picture in picture** can't reach a video inside a frame from another site (a cross-origin iframe, as on many embedded players); you'll see *Picture in picture isn't available here*
- **Find on page** falls back to a simpler page search on older WebView2 runtimes, which may not highlight every match
- Extensions run on Edge's engine: a few features only full browsers offer may not work. Windows 10 needs Microsoft's free **WebView2 Runtime**
- Private tabs are never unloaded, can't be pinned or grouped, and their downloads aren't remembered
- Private tabs **with extensions** keep their data on disk (in a throwaway profile) until the last private tab closes; then it's cleared and deleted (or at the next start, after a crash). Without extensions allowed in private tabs they stay fully InPrivate (nothing on disk)
- Extension **keyboard shortcuts** and **right-click menu items** aren't run by the engine; Arctolite maps each extension's "open panel" shortcut (and Bitwarden's Ctrl+Shift+L) itself. Bitwarden's inline autofill menu (the icon in login fields) works in the page
- **iCloud Passwords** talks to iCloud for Windows through Arctolite's own native-messaging bridge, which relies on WebView2 letting apps attach to extension background workers. If Apple's helper refuses a browser it doesn't recognise, use the 🔑 button's *Open the iCloud Passwords app* and copy the login across

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

It uses the **Microsoft Edge WebView2** SDK and runtime. Ad-blocking filter lists are downloaded at run time and aren't included.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
