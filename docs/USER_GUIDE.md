# Arctolite user guide

**Arctolite** is a full-screen, touch-first app launcher for Windows 11 (and 10), in the spirit of iPadOS and Launchpad,
with every Arctolite app built in: one exe, `Arctolite.exe`, for x64 and ARM64. Each app opens from its tile on Home or with
`Arctolite.exe --<app>`. It runs alongside Explorer: no taskbar or Start menu replacement, no code injection, no admin rights.

Arctolite was called **LaunchGlass** up to version 1.21.0 and **Arctolite Launch** from 2.0 to 2.5: see *Upgrading from 2.x* below.

## Install

1. Download `Arctolite-x64.exe` (Intel/AMD) or `Arctolite-ARM64.exe` (Snapdragon) and copy it to the PC.
2. Double-click it. A short illustrated **intro** comes first (one topic per page: swipe left or right, drag with the mouse or pen, swipe sideways on the touchpad, use the Left/Right
   arrow keys or **Skip**; swiping or scrolling up and down only scrolls the page; replay it later from
   Settings › General › *Show the intro again*; after an update you're asked once, *See what's new?*). Since 3.1 **each page has its own
   settings**, applied as you touch them:
   - **Welcome** (the first page) already lets you pick **Match Windows**, **Light**, **Dark** or **OLED black** for the launcher and every app; the intro switches to it straight away
   - **Home screen:** the search bar, the time and date, the window bar, and *Choose apps*
   - **Widgets:** on or off, their size, and adding one
   - **Edges:** edge handles on or off, what **each handle's gestures** do (any action), and the launcher's own handle
   - **Assist & Orbit:** on or off
   - **Arctolite Center:** on or off, its handle and scrolling at the top edge
   - **Looks:** **Match Windows**, **Light**, **Dark** or **OLED black** for the launcher **and every app**, and the accent colour
   - **Choose your apps:** every built-in app, all ticked; untick the ones you don't want on Home (see *Choose your apps* below)
3. Then the welcome screen offers **Install for me** (per-user, appears in Settings › Apps, no admin) or keep it portable, plus
   start-at-sign-in, a desktop shortcut and the taskbar. It **only asks what the intro didn't cover**: if you skipped pages, it also asks how
   Home should look (widgets, time and date, window bar), the look for every app and the edge handles.
   After setup an **interactive tutorial** runs on your real home screen: each step lights up one thing (the rest is dimmed) and
   waits for you to try it, or tap **Next**: swipe to the next page and the App Library, make and open a folder, right-click (or
   touch and hold) an app for its menu and *Change icon…* (iOS icons too), touch and hold a widget, **+** to add widgets, the Wi-Fi /
   Bluetooth / battery icons for Arctolite Center and notifications, search, edge handles, Ask AI (**Ctrl+Alt+I**) and Settings.
   Each step **shows itself first**: a finger moves to the thing and Arctolite does it for real (the pages swipe, a folder is made,
   a widget's sheet opens and its colour changes, the sample search *12 mi in km* is typed…), then it's your turn. Touch anything
   to stop a demo; **Replay this step** plays it again. With *Reduce motion* there's no finger and things just change.
   **Everything the tour changes is put back when it ends**, however it ends (even if Arctolite closes mid-tour: the next start puts it back).
   Steps for things you've switched off are left out; **Skip tour** ends it. Take it again from Settings › General › *Interactive tutorial*.
4. **Portable mode:** download **Arctolite-Portable-x64.zip** (or **-ARM64.zip**), unzip it anywhere (a USB drive works)
   and run `Arctolite.exe`. Or put a file named `portable.txt` next to any `Arctolite.exe`, or rename the exe to
   `Arctolite-Portable.exe`. Settings and the apps' data then live in `ArctoliteLaunchData` beside the exe, and it
   never installs itself or registers with Windows (no start at sign-in, shortcuts, taskbar pin or default apps).

Windows SmartScreen may warn because the exe isn't code-signed: choose **More info › Run anyway**.

### If the launcher doesn't appear

- Wait about 10 seconds, then **open `Arctolite.exe` again**. A copy that's frozen or not listening is ended and a fresh one starts
  (a copy that's only slow to start is given time first).
- A start that hangs before the launcher first draws restarts by itself in **safe mode**, and a start that never reached the screen makes the
  next one a safe one. **Safe mode** uses the plain blurred wallpaper and leaves out the search-bar placement, page resume, what's-new and
  Edges for that session. Start it on purpose with **`Arctolite.exe --safe`**.
- A launcher that started but isn't on screen is brought back by itself (on the primary screen if it was left off-screen).
- Every start writes its steps to `%LOCALAPPDATA%\ArctoliteLaunch\Logs\arctolite.log`. If it still doesn't show, please attach that file
  to an issue on GitHub.

## Upgrading from 2.x

- **Just open `Arctolite.exe`.** If Arctolite Launch 2.x (`ArctoliteLaunch.exe`) is installed, Arctolite closes it, installs itself in the
  same folder and moves everything over: the start-at-sign-in entry, Start menu and desktop shortcuts, taskbar pins, Open-with file types,
  the apps' `arctolite-…:` links (notifications) and the Apps & features entry. Then it removes the old exe.
- **Your settings, layout and data stay where they were** (`%LOCALAPPDATA%\ArctoliteLaunch` and `%LOCALAPPDATA%\Arctolite\<App>`).
- **Single apps and Arctolite Home:** if you installed separate app exes (2.4/2.5) or Arctolite Home, Arctolite asks once whether to remove
  them. Only their install folders, shortcuts and Apps & features entries go; their data stays, and the built-in apps use the same data.
- **Looks:** a Frosted or Gray look you had picked becomes *Match Windows*, and the *See-through blur* background becomes the blurred
  Windows wallpaper. See *Looks* below.
- **From LaunchGlass:** Arctolite still moves LaunchGlass's settings, layout, custom icons and backups (`%LOCALAPPDATA%\LaunchGlass`) over
  on first start, and LaunchGlass backups still restore (Settings › Backup and restore).

## Opening it
- **Ctrl + Alt + Space** (changeable), the tray icon, the desktop/taskbar shortcut, a hot corner,
  the optional edge handle (tap or swipe it), or automatically when a 2-in-1 enters tablet posture.

## Using it
| Touch | Mouse / keyboard |
|---|---|
| Tap an icon: open | Click / Enter |
| Swipe left/right: change page | Wheel, Page Up/Down, arrow keys |
| Touch and hold: app menu; keep moving to drag | Right-click / Shift+F10 / Menu key |
| Hold empty space: edit mode | Right-click background › Edit Home Screen |
| Drag onto another app: make a folder | same with the mouse |
| Drag to the screen edge: next page | same |
| Pinch: resize icons | Settings › Icons |
| Swipe down: search · Swipe up: close | Just type · Esc |
| Tap empty space: leave edit mode | Esc / Done |

Removing an icon never uninstalls anything. Uninstall is a separate, confirmed menu item.

## Search

The search bar sits centred over your app grid (at the top or the bottom) and is exactly as wide as the icons. Just start typing anywhere on Home (or swipe down, or press Ctrl+F). The first result is selected, so **Enter runs it**; the arrow keys move through every row.
With an empty search box you see your recent searches, favorites and most-used apps.

Results come in this order:

- **An answer** (tap or Enter copies it):
  - **Calculator:** `12*(3+4)` = 84, `2^10`, `sqrt(16) + abs(-2)`, `200 * 15%`, `max(1, 7, 3)`, `0x10 + 1`, `round(2.5)`, `3 > 2 ? 10 : 20`.
    Functions: sqrt, abs, sin, cos, tan, asin, acos, atan, ln, log, exp, round, floor, ceil, min, max and more; constants pi, e and tau.
  - **Conversion:** `5 km in miles`, `72 f to c`, `1 GiB to MiB`, `8 Mb in MB`, `60 mph to km/h`, `2 cups to ml`, `10 lbs in kg`, `6 feet to cm`
    (length, mass, temperature, volume, speed and data).
  - **Currency:** `100 usd to eur`, `€50 in gbp`, `20 dollars in yen`, `$5 cad to usd`. Any three-letter code works. Rates come from
    open.er-api.com once a day (no account, nothing personal is sent) and are kept for offline use; the row says which day they're from.
- **Apps** (fuzzy and typo-tolerant, as before).
- **Ask Arctolite AI**: when what you typed looks like a question (three words or more, or ending in `?`), this row
  opens Arctolite AI and answers it privately on your PC, with sources. When Arctolite AI's model is already loaded, a short answer
  appears right under the row.
- **Settings:** about 85 pages of Windows Settings by name or keyword: *bluetooth*, *wallpaper*, *dark mode*, *night light*, *uninstall*, *windows update*…
- **Files and folders** from the Windows Search index (Documents, Desktop, Pictures and the other indexed places). Touch and hold a file for
  *Open file location* and *Copy path*.
- **Search the web** for what you typed, with the browser's search engine (in Arctolite Browser in Launch; in your default browser in Home).

Each kind can be turned off in **Settings › Advanced › Search**: *Files and folders*, *Windows Settings pages*, *Calculator and conversions*,
*Currency conversion* and *Search the web*.

## App Library

It's on by default, after your last Home page (with three pages of apps it's the fourth); turn it off with **Settings › Layout › Home › Show App Library page**
(the page is then gone, and swiping goes straight from page to page).

- One page of smart folders: *Productivity*, *Internet*, *Communication*, *Media*, *Games*, *Creativity*, *Development*,
  *Education*, *Utilities*, *System* and *Other*. Apps come from the Start menu (yours and all users'), desktop shortcuts
  (yours and the public desktop), taskbar pins and installed programs (App Paths, Store apps), each listed **once**
  (same program, same app id or same name = one app). Folders are chosen from known apps, the program's description,
  its Start menu folder and its publisher; Steam and Epic games always go in Games, and a category you set on an app wins.
- The folder cards are sized to fill exactly one page. Each shows as many big icons as fit (tap to open) and a cluster of
  small ones; tap the cluster, the card or its name to open the whole folder, which scrolls.
- The **App Library** search field at the top lists every app A–Z; Enter opens the first one.
- A **Hidden** folder (with a lock) shows the apps you've hidden, after Windows Hello or your PIN if hidden apps need unlocking.
- It's hidden while you edit Home, and goes back to its folders when you leave it.

## Custom icons and icon packs

- **One app:** touch and hold it (or right-click) › **Change icon…** › *Choose a picture or icon file…*. PNG, ICO, WebP, GIF, JPEG, BMP and TIFF
  work, and so do `.exe` and `.dll` files (their own icon). Transparency is kept; pictures are fitted into a square, never cropped.
- **Keep as is (no shape)** shows your picture exactly as drawn, with no squircle, plate or rounded corners (on Home, in folders and in the dock).
- **Icon packs:** *Use an icon pack folder…* (or Settings › Icons › *Icon pack*) takes a folder of pictures named like your apps,
  for example `Google Chrome.png` or `chrome.png` (the app's name or its program's name; case, spaces and punctuation don't matter).
  Apply it to one app or to **every app on Home and in the dock** at once. Pack icons are kept as drawn.
- **Reset icon** puts one app's own icon back; Settings › Icons › *Custom icons* › **Reset all** does every app.
- SVG files aren't supported: use PNG or ICO.

## Hide and lock apps

- **Hide app** (touch and hold an app) takes it off Home and out of search, with Undo. Hidden apps are listed in **Settings › Privacy** (*Unhide*)
  and in the App Library's Hidden folder.
- **Lock app…** makes the app ask for **Windows Hello** (face, fingerprint or your Windows PIN) or your **app-lock PIN** before it opens,
  from Home, the dock, search or the App Library (and *Open as administrator*). *Remove lock* undoes it, after unlocking.
- **Settings › Privacy:**
  - **App-lock PIN:** 4 to 8 digits, used when Windows Hello isn't set up or you cancel it. Only a salted hash is kept, never the PIN.
    After five wrong tries you have to wait a little longer each time.
  - **Use Windows Hello** (on): asked first when it's set up on this PC (Windows Settings › Accounts › Sign-in options).
  - **Hidden apps need unlocking** (on): seeing the list of hidden apps asks for Windows Hello or your PIN too.
  - The lists of locked and hidden apps.
- To lock an app you need Windows Hello or a PIN; if neither is set up yet, Arctolite asks you to set a PIN first.
- A lock guards opening the app from the launcher. It doesn't stop the app from being started some other way in Windows.

## Edit mode: move or remove anything

Touch and hold an empty part of Home or of the top bar (or choose *Edit Home Screen* in a widget's menu). Like on an iPhone, everything jiggles and gets a **−** badge:

- **Top bar:** drag the time, Files (This PC), volume, brightness, Arctolite Center, the search bar, Wi-Fi/Bluetooth/battery, windows, add, settings, power or close to a new place, or across to the other side. Tap **−** to remove one (Undo is offered).
- **Widgets:** drag one up or down, or to the other side of the screen. Tap **−** to remove it.
- **Clock and date:** right-click or touch and hold the time in the top bar (or Settings › Layout › Home › **Clock and date**) to customise it with a live preview: show or hide the time and the date, 12 or 24 hours (or like Windows), seconds, the date format (*Mon 7 Dec*, *Monday, December 7*, *07/12/2026*, *12/07/2026*, *2026-12-07* or your own pattern, checked as you type), the date below, above or beside the time, the font (a short list with previews, or search every installed font), weight, size, colour (like the look, the accent, any colour, or an animated palette), a text shadow, and left, centre (when the search bar isn't in the top bar) or right.
- **Edit bar:** **Widget** adds a widget, **Top bar** puts back anything you removed. **Done** (or Esc) finishes.

## Looks

- **Light, Dark or OLED black:** for the launcher in Settings › General › Theme (OLED black also turns the wallpaper black), and for
  each app in its own menu or settings. **One choice for every app:** the intro's *Looks* page (or setup) sets the launcher and every
  Arctolite app at once, including apps you haven't opened yet; an app's own setting can still differ afterwards. Until you pick one, it **matches Windows' light or dark app mode** and follows it when it
  changes; after picking, **Match Windows** goes back. The chooser marks the look in effect and says *Matches Windows* while it follows.
- Bars, menus, sheets and toasts in the apps are solid and easy to read.

## Liquid glass

- **Flat (no glass):** Settings › Appearance › *Flat (no glass)* turns every glass surface (widgets, search bar, dock, window bar, menus, Arctolite Center, buttons) into a clean solid surface with a hint of your accent color, like Material design. **Surface opacity** then makes Home's surfaces see-through, down to no background at all.
- **Accent glow:** Settings › Appearance › *Accent glow* (on by default, also on the intro's Looks page) puts the AI island's own glow (drawn the same way, so it looks identical), slowly turning, outside accent buttons, selected choices, switches that are on and sliders' filled part. By default the glow is exactly the island's (same colours, strength and speed), so black switches and sliders stand out on dark looks through the multicolour glow itself. **Include accent colour** (off by default) adds your accent, exactly as it is, to the glow's colours. Optional places: **Glow on the time** (off by default; also in the clock's own settings), **Glow on widgets** (off by default; each widget can choose *Like all widgets*, *On* or *Off* when you touch and hold it) and **Glow on the window bar** (the active window in Home's window bar; on by default). Colours: **Island** (the island's own), Gemini, Aurora, Sunset, Ocean, Neon, **Accent only**, or **Custom** (2–5 colours of your own); **Strength** subtle (the island at rest), normal (the island thinking) or strong; and **Speed**. It stays still with Reduce motion, and with Windows' battery saver or energy saver while **Pause glow animation in battery saver** is on (the default), and hides when Arctolite's animations are off. A glow nobody can see (its window minimized, hidden or on another virtual desktop, the display off, the PC locked) stops moving and picks up in step when it's back. If a glow looks or behaves wrong on your PC, Settings › Advanced › **Compatibility rendering** goes back to 3.16.3's way of drawing it.
- **Device class:** Settings › Advanced › *Device class* (Auto by default). Auto treats a PC with an older graphics card or software rendering, less than 8 GB of memory, or 4 logical processors or fewer as *Light*: nothing looks different, but at most 6 glows turn at once in a window (12 otherwise), more start-up work waits until Home is on screen, and idle models may be unloaded sooner. Pick *Standard* or *Light* to override it; the log notes the detected class at each start.

- **OLED black:** Settings › Background › *OLED black* makes everything behind your apps pure black, and the glass black too, so an OLED screen's pixels stay off.
- **Invert text color** (Settings › Appearance): dark text on light glass when your wallpaper is very light, or light text on dark glass. It changes the time, widgets, app names and every panel at once.

- Panels, menus, the search bar and buttons show a blurred, color-boosted and slightly magnified view of the wallpaper behind them.
- Each one has a bright glass edge, a top sheen and a springy press.
- Turn it on or off, and adjust the tint, in Settings › Appearance › Glass.
- Over video, Mica/Acrylic or animated gradients, the glass keeps its edge and sheen but uses a thicker tint so text stays readable.

## Window bar

The button at the **right end** of the window bar opens the **system tray**: Arctolite steps aside and opens Windows' hidden-icons (^) flyout by the clock.

- A large, touch-friendly taskbar inside the launcher, with one button per open window. It runs along the **bottom** (standard), the **top**, or down the **left** or **right** side: Settings › Layout › Window bar position.
- **Tap** a window to switch to it, and **swipe along the bar** to see more.
- **Make it bigger or smaller:** drag the little handle on its inner edge (the edge facing the screen). Settings › Layout has exact sizes too.
- **Snap layouts by touch:** drag a window's button into the screen (up from the bottom, down from the top, sideways from a side), then drop it on Left half, Right half, a quarter, a third or Full screen.
  - After a half or third, Arctolite asks which window goes on the other side.
  - Drop it on **Close window** to close it, or tap its ×.
- **Group windows** (optional): one button per app with a count. Tap it to pick a window, or choose "Close all".
- **Touch and hold** (or right-click) for Minimize, Open again, Add to Dock and Close.
- The **Windows** button on the left opens the full switcher with live previews.
- Turn it on or off (or move it) in Settings › Layout › Window bar.

## Dock

- A liquid-glass shelf of favourite apps along the bottom, like on a Mac.
- It starts with your favourites, your most-used apps and common ones like Edge, File Explorer and Settings.
- Its icons follow your **icon style** (glass plate, frosted squircle or rounded), just like Home.
- **Mouse:** icons magnify under the pointer and bounce when an app opens. A dot shows which apps have a window open.
- **Add an app:** drag it from Home onto the dock, or choose *Add to Dock* in its menu.
- **Reorder:** with a mouse, drag sideways. With touch, hold an icon first, then drag.
- **Stays put:** the dock sits just above the window bar and keeps the same icons on every page.
- **More apps than fit:** swipe the dock sideways, or use the mouse wheel or two fingers on the touchpad over it.
- **Remove:** drag it up and away, or use its menu.
- The button at the end of the dock opens the window switcher.
- Size, magnification and the running dots are in Settings › Appearance › Dock.

- **Folder stacks:** Downloads is added for you, and you can add any folder from the background menu or Settings.
  - Tap a stack to fan out its newest files.
  - Tap a file to open it, or touch and hold it for Show in folder and Copy path.
- **Recent apps** (optional): your last 3 apps appear after a divider at the end of the dock.

## Drag and drop files

Drag files out of a dock stack (with a mouse, just drag; with touch, hold a file, then drag), or from File Explorer on another screen. Drop them:
- **On a dock app or a Home app** to open them with that app.
- **On a dock folder stack or the File Explorer button** to move or copy them there. On the same drive they move; to another drive they copy. Hold Ctrl to copy or Shift to move. Windows' own progress and "replace or skip" dialogs appear if needed.
- **On an empty part of the dock** to add them to the dock. Folders become stacks.
- **Anywhere else on Home** to add shortcuts.

While you drag, the target lifts or lights up and a hint says what will happen.

## Customizing

- **Customize** (in edit mode, the background menu, or Settings › Dock and window bar) puts the most-used options on one sheet and previews them live:
  - Show or hide the dock, the window bar, app names, the File Explorer button and recent apps.
  - Columns, rows, icon size, name size and spacing.
  - Dock icon size and magnification.
  - Window bar height and button width.
- **Settings › Dock and window bar** has everything for the bottom of the screen: sizes, title or icon-only buttons, recent-app count, files per stack, grouping, and the drop behavior.

## Widgets

Widgets sit beside your apps on Home, like on an iPhone or iPad. Calendar, Weather, Sticky Note and Now Playing are there to start with.

- **Change a widget:** touch and hold it (or right-click). A customize sheet with big buttons opens: **Small**, **Medium** or **Large**, the **style** (glass, solid or see-through), the note colour, clock format or temperature units where they apply, the widget's own settings, **where it goes** (the other side, up or down, every page, just this page or another page), *Edit Home Screen*, *Add a widget…* and **Remove widget** (with Undo). Changes show right away.
- **Add more:** tap **+** at the top of Home › **Add a widget** (or touch and hold an empty part of Home › **Add a widget**, or Settings › Appearance › Widgets › Add). The gallery shows a preview of every widget; pick one to customise it before it's added: a live preview with its size (drawn to scale), the left or right column, every page or just this one, and all its own options (style, note colour, clock face, Bluetooth devices…). **Add widget** puts it on Home as you set it up. **+** › **Add an app** adds apps as before.
- **All widgets:**
  - **Calendar:** today and the month. Use the ‹ › buttons for other months. Pick its color (touch and hold › Calendar color).
  - **Weather:** temperature, conditions and the next days. Tap it to choose the location: **your Wi-Fi / internet connection**, **your location** (Windows location; turn on *Let desktop apps access your location* in Windows Settings › Privacy › Location), or **a city** (type *City* or *City, State*, like *Cincinnati, OH*).
  - **Sticky Note:** tap and type; it's saved as you go. Dark smoked glass by default (notes on the old frosted-blue default switch to it once), or yellow, pink, green, blue, purple, **white**, **black** (white writing) or clear glass.
  - **Now Playing:** the album art on the side, with the title and previous, play/pause and next beside it, for Spotify, YouTube in any browser, Netflix, **Arctolite Player** and any app that shows media controls in Windows. No color, just glass. With nothing playing it shrinks to just the three buttons (play resumes whatever played last). Arctolite Center shows the same.
  - **Clock**, **World Clock** (add or remove cities), **Calculator**, **Battery**, **Photos** (a slideshow from Pictures or a folder you pick), **Tile Puzzle** and **Timer**.
  - **Clock faces:** touch and hold the Clock › **Clock face**: Classic, Light numerals, Paper, Glass, Minimal dark, **OLED black** (true black, thin glowing hands), Classic black (numerals), Chronograph, Neon (accent glow), Roman dark and Railway. **Second hand:** automatic, off, the face's own colour or the accent colour.
  - **System Monitor** (was *CPU & Memory*): small shows CPU and memory gauges; medium adds a one-minute CPU sparkline, the system drive and network speed; large adds the GPU (when Windows reports it) and up to three drives. It only measures while it's on screen.
  - **Charging** (small or wide): the watts your laptop takes while charging and **Full in …** (or, on battery, what it uses and the time left), with a sparkline of the last 15 minutes in the wide size. It says what the number is: with a platform power meter (Intel PSys, through Windows' energy meter interface) it's an estimate of the charger's output (the PC's own use plus what goes into the battery); otherwise it's **Battery charging at N W**, only the power going into the battery. Windows doesn't let apps read the USB-C charger's negotiated wattage, so that isn't shown. The time to full allows for charging slowing down above 80%. Choose what it shows when you add it or touch and hold it: watts, time, charge level, graph. It reads only while you can see it.
  - **Bluetooth Batteries:** the charge of connected Bluetooth headphones, earbuds, mice, keyboards, controllers and pens. Touch and hold to customise it (each widget keeps its own choices): **Level style** ring, bar, column or percentage only; **Level colour** automatic (green above 50%, amber 20–50%, red under 20%), accent, green or any custom colour; **Layout** large or compact (more devices); **Show device names** (turn it off for a minimalist look: just each device's icon and level); and per device **rename**, **icon** (headphones, earbuds, mouse, keyboard, controller, phone, watch, speaker, pen, Bluetooth or the device's own), **show/hide** and **order**. *Check now* and *Bluetooth settings* are there too.
  - **Countdown:** days (or hours) to go until the dates that matter. Touch and hold › *Add a countdown…*: a title, a date (quick picks for a week, a month, 100 days, New Year) and an optional time. Up to 12 per widget; the large size lists five.
  - **Rainmeter Skin:** shows a Rainmeter skin on Home, without Rainmeter installed. Touch and hold › *Choose a skin…* and pick the skin's `.ini` file (from `Documents\Rainmeter\Skins` or anywhere). Variables, `@Include`, styles, Time, CPU, memory, disk, network, uptime, Calc and String measures, and String, Image, Bar, Roundline, Rotator and Shape meters work. **Plugins, WebParser, Lua scripts** and bangs other than opening a file or address aren't supported (those parts stay empty).
  - **Windows Widgets:** opens Windows' own Widgets board (news, weather, sports…). Windows doesn't let other apps host those widgets, so this is a shortcut to the board.
- **Space for apps:** a side without widgets is used by your apps: the grid stays centred under the search bar and gets extra columns on that side. To keep the apps exactly centred with room on both sides anyway, turn on Settings › Appearance › Widgets › *Keep space on both sides*.
- **Move them around:** in edit mode, drag widgets up, down or to the other side (see *Edit mode* above).
- **Settings › Appearance › Widgets:** turn all widgets off or on, edit each one, make them all bigger or smaller, **space above and below** the left and right columns (for more room under the clock), the calendar color, and the weather location and units.
- With less room (a narrow or portrait screen), everything moves to the left side; on very small screens widgets step aside.
- **If the weather says Arctolite is blocked:** Windows Security or another firewall, antivirus or VPN app is stopping Arctolite from going online. Tap the weather widget › *Open firewall settings*, allow Arctolite, then Refresh.

## Icons

**Arctolite's own apps** have flat, Material-style icons (since 3.1): a solid, vivid tile colour per app with a flat white symbol and a small
**A** badge; Home and the dock show them as they are, with no glass behind them. For **other apps**:

Every app icon is an iOS-style **squircle** of tinted glass: the colour that appears most in the icon, see-through over a frosted copy of your wallpaper, with a curved highlight and a bright rim. The app's own symbol stays solid. Settings › Icons › **Glass** sets how see-through it is (Solid makes the colour fully opaque). Icons with transparent edges are filled with the colour that appears most in the icon (a lighter or darker shade when the icon is basically one colour, so it stays visible), and Store-app icons that Windows drew on your accent colour lose that plate first. To go back to the icons as they come, choose another **Icon shape** in Settings › Icons. For the other shapes, **Symbol size** sets how big each icon is in its space. **Sharper icons** (on by default) trims small icons and enlarges them with sharpening, and gives Store apps their big logo, so icons stay crisp at large sizes. Also there: **Squircle fill** (*Icon color*, or *Clear glass* for plain frosted glass with no color), **Symbol size** (how big each app's symbol is inside its squircle) and **Glass** (how see-through it is).

## App names and fonts

- Settings › Icons › Labels: **Show app names** (off for a clean, icons-only Home), **Wrap long names** onto up to two or three lines (they also use the space between icons), and a **Silver gradient** on names and the clock.
- **Accent color:** Settings › Appearance, right under Liquid glass: **Black** (#000000, the default since 3.11; setups still on the old default, Arctolite blue, move to black once), **Arctolite blue** (#15CEEB), Windows' accent or your own color. Every Arctolite app uses the same accent. A black (or very dark) accent is drawn exactly as chosen, without the glass sheen; on a dark or OLED background its buttons and switches get a thin light outline so they still stand out.
- Arctolite apps are labelled plainly — **Files**, **Player**, **Voice Memos**, **Center**… — on Home, in the dock, folders, the App Library and search. Typing "Arctolite Files" or the old "A-Files" still finds them; where another app has the same name (Windows' Photos, say), search and the App Library add a small **Arctolite** tag to the Arctolite one.
- Text uses an iOS-style font: **San Francisco (SF Pro)** if it's installed on your PC, otherwise **Inter**, which is built into Arctolite and looks very close. Pick any other font under **Label font**.

## What's on Home

At first setup (and in Settings › Application management) tick what Home should show: **Start menu apps**, **Microsoft Store apps**, **Desktop shortcuts** and **Games** (Steam and Epic), in any combination. Tick nothing to start empty and add apps yourself. Changing the ticks later rebuilds Home A to Z, with Undo.

## Grid layout

- **Automatic columns** (on unless you move a Columns slider): Home fits as many columns as the width between the widgets
  and the screen edge allows, centred there, so removing the right-hand widgets fills that space with apps. The rows stay as set.
- Changing the rows or columns refills every page in order, so there are no near-empty pages.
- Settings › Layout › **Fill empty spaces** moves icons up so every page is full; **Reset layout** puts rows, columns, icon size, spacing and margins back to how they started.

## Arctolite Center

Ways to open it, over any app (Netflix, a browser, even the desktop):

- **The top edge panel:** a glass tab at the top of the screen. Swipe it down, tap it, or scroll over it. After 10 seconds it fades away completely but keeps working: swipe down from anywhere along the middle of the top edge, or move the mouse there to bring it back.
- **On the home screen:** swipe or scroll down, wherever the pointer is.
- **Scroll at the top edge:** push the pointer against the very top of the screen and scroll with the mouse wheel or two fingers.
- **Ctrl+Alt+C**.
- **Inside the launcher:** tap the Wi-Fi, Bluetooth and battery status at the top right, or scroll over the top bar.
- **Tray icon menu**, or **right-click Arctolite on the taskbar** › Arctolite Center.
- **A taskbar button of its own:** Settings › Touch & touchpad › Arctolite Center shortcut › Add. Then right-click "Arctolite Center" on the desktop › Pin to taskbar.

Arctolite Center shows:

- **Brightness:** a slider for the built-in screen, plus one per external monitor that supports DDC/CI.
- **Sound:** volume, mute, and **Sound output**, a one-tap list of speakers, headphones and Bluetooth devices.
- **Battery and network:** battery level, time left or charging, and Battery saver; the Wi-Fi network you're on and its signal. Tap either for its settings or the Wi-Fi list.
- **Tiles:** Wi-Fi, Bluetooth and Airplane mode (tap to switch; right-click for their settings), Mute, **Rotation lock** (tablets and 2-in-1s), **Keyboard** (shows or hides the touch keyboard), Night light, Focus and Battery saver.
- **Now playing:** artwork with previous, play/pause, stop and next for whatever app is playing (Spotify, YouTube, Netflix…).
- **Quick actions:** Screenshot, Windows (the switcher), Lock, Settings.

Swipe up, tap outside or press Esc to close it. It also opens over Arctolite's own full-screen apps (Notes, Browser…). The handle steps aside during exclusive full-screen games and presentations, but stays over full-screen video like Netflix. Change its position (top center, left or right, or off) in Settings › Touch & touchpad.

**Colours of its own:** Settings › Control Center lets Arctolite Center look different from the rest of Arctolite, like a phone's quick panel: presets (Default, One UI, iOS, OLED, Neon, Pastel), the panel's colour, opacity and frost, tile colours on and off (tile, icon, text), the brightness and volume sliders' fill (accent, a colour, a gradient, or animated with the accent animations and palettes) and track, and the corner radius, with a live preview.

## Notifications and Live Activities

Arctolite's apps notify through one place: a banner slides in at the top (tap it to open, swipe it up to put it
away), and everything collects in **Notification Center**, a column beside Arctolite Center (left or right),
grouped by app until you dismiss it (× or swipe sideways, or Clear all). **Settings › Notifications** has per-app
switches, Do not disturb, banners over every app, when Windows' own notifications are also used, and Live
Activities: running timers, the stopwatch, recordings, downloads and what's playing, live at the top of
Notification Center (they never sit on top of your screen). Other apps' Windows notifications (Phone Link…) can be
shown too, as an opt-in: see [NOTIFICATIONS.md](NOTIFICATIONS.md).

## Open windows from the bottom edge

A home-bar pill sits just above the taskbar, over any app. Swipe it up, tap it, or scroll over it to see every open window with live previews. You can also push the pointer against the very bottom of the screen and scroll. On the home screen, swipe or scroll up. Like the top panel, it fades away after 10 seconds and keeps working along the middle of the bottom edge.

**Slide sideways along the pill to switch apps**, like the home bar on a phone: slide right for the app you used before, keep sliding (or slide again quickly) for older ones, and slide left to come back. Turn it off in Settings › Touch & touchpad.

## Sound and brightness

Two buttons beside the search bar, on every page:

- **Sound:**
  - Volume slider and a big mute button.
  - Your playback devices (built-in speakers, headphones, Bluetooth speakers, monitor or HDMI audio). Tap one to switch everything to it.
  - Shortcuts to connect a Bluetooth device, Sound settings, and per-app volumes.
  - Scroll the mouse wheel over the button to change the volume.
- **Brightness:**
  - A slider for the built-in screen, and for each external monitor that supports DDC/CI. On many monitors you turn this on in the monitor's own menu.
  - Shortcuts to Night light and Display settings.
  - Scroll over the button to change the built-in screen's brightness.
- Either button can be hidden in Settings › Appearance › Top bar.

## Arctolite apps

Arctolite has **every Arctolite app built in**: 25 of them, all inside `Arctolite.exe`. The first time it starts, **Choose your apps** puts the ones you tick on Home
(and Arctolite Browser in the dock). Delete any you don't want later: touch and hold › *Delete shortcut*, and it stays deleted. When a later version
brings new apps, they're offered once with a small *New apps* prompt. Each app opens from its tile, the dock, search or the App Library, or with
`Arctolite.exe --<app>` (`--music`, `--files`, `--maps`…), with a file, address or link after it where the app takes one
(`Arctolite.exe --files "D:\Photos"`). There are no separate app exes any more.

Every app has big touch targets, sheets instead of small dialogs, **Esc** to close the top sheet or menu, **Light**, **Dark** and
**OLED-black** looks (matching Windows until you pick one), modern slim scroll bars and the shared accent. Every app **opens full screen**, covering the taskbar, with **full screen**,
**minimize**, **maximize** and **close** buttons at the top right; leave full screen and that app opens as a maximized window next time.
**F11** toggles full screen (Esc no longer leaves it). **Closing the Arctolite app you're using brings Arctolite back** instead of the
window that was behind it (turn it off in Settings › General › *Show Arctolite when an app closes*). Each one's README has the full feature list, its keyboard shortcuts and what's good to know.

Arctolite also hands the next few weeks of **alarms, event alerts and reminders** to Windows every time it starts, so they keep
ringing even if you haven't opened Clock, Calendar or Reminders for a while.

### Arctolite Files ([README](apps/ARCTOLITE_FILES.md))
A file manager made for touch. Open it from the File Explorer button, a dock folder, Arctolite's taskbar menu, or `Arctolite.exe --files [folder]`.

- **Browse:** tap to open, touch and hold (or tap the circle) to select; big back, forward and up buttons; tap the path to jump. The side bar has your places, drives and **Tags**.
- **Act:** a bar of big buttons: Open, **Copy**, **Cut**, **Copy to…**, **Move to…**, Rename, Delete, and More (Open with, zip or unzip, Copy path, Show in File Explorer, Properties). The clipboard is shared with File Explorer; copy, move and delete use Windows' own engine and the Recycle Bin.
- **Two panes, only when you want them:** the paste bar offers **Side by side**; then **Copy to other side** / **Move to other side** are one tap.
- **Tabs:** `Ctrl+T` or **+**; middle-click a folder for a background tab; *Reopen my tabs next time* in ⋯ › Options.
- **Views:** tiles, list or **columns** (with a preview pane), per tab. **Folder sizes** show in the list and column views.
- **Colour tags:** select › *Tags* (rename the colours in Options); the side bar's Tags section lists everything with one.
- **Search:** typing filters the folder; **Enter** searches every subfolder, using Everything (if it's running) or the Windows Search index first.
- **Undo** (`Ctrl+Z`) moves, renames and deletes. **Tools** (⋯ › Tools…): batch rename (or `F2` with several selected), find duplicate files, storage map, file hashes, open terminal here.
- **Ask Arctolite AI about this file** (or picture) in a document's or picture's menu.

### Arctolite Player ([README](apps/ARCTOLITE_PLAYER.md))
Plays every video and song with VLC's engine built in. Open a video or song in Arctolite Files, from the taskbar or tray menu, or `Arctolite.exe --player "file"`. The first time, it unpacks the video engine (a few seconds, once).

- Big controls, a **seek preview** picture, **pinch** to fill the screen, picture in picture, speed, audio tracks and picture sizes.
- **Finger gestures:** swipe up and down on the left for brightness and on the right for volume, swipe sideways to seek, double-tap the left or right third to skip (the middle toggles full screen), touch and hold for 2× speed.
- **Pick up where I stopped:** Always (with a *Start over* button), Ask, or Never.
- **Chapters** and **Skip intro** (from chapter names, or mark an intro once per folder in More › *Intro starts here* / *Intro ends here*).
- **Playlist and Up next:** Play next, Add to Up next, reorder, shuffle, `.m3u8`.
- **Subtitles:** delay (`G` / `H`), size, colour, box and position, text encoding, and **Download subtitles** from OpenSubtitles.com with your own free API key.
- **Sound and picture:** equalizer and night mode, audio delay, brightness / contrast / saturation / hue / gamma, deinterlacing, rotate.
- **Make it the default player:** player settings (or Settings › Dock and window bar › Arctolite Player) › *Make Arctolite Player the default*.

### Arctolite Photos ([README](apps/ARCTOLITE_PHOTOS.md))
Your pictures like on an iPhone. Open a picture in Arctolite Files, from the taskbar or tray menu, or `Arctolite.exe --photos`.

- **Library** of Pictures (and OneDrive's) plus folders you add, newest at the bottom; pinch for bigger or smaller thumbnails. **Albums:** Recents, Favorites, Videos, Screenshots and each folder.
- **Viewer:** pinch, double-tap or Ctrl+scroll to zoom where you point, drag to look around (it glides; arrow keys too), tap the zoom pill to reset; swipe for the next photo when not zoomed, swipe down to close; Copy, Favorite, Info, Rotate, Delete; ⋯ for slideshow, flip, save as, wallpaper and more.
- **HEIC, AVIF, JPEG XL and camera RAW** open without Windows' Store extensions.
- **Live Photos and motion photos** have a LIVE badge: press and hold to play.
- **Compare two photos** side by side with linked zoom (library button, or *Compare with…* in the viewer).
- **View size:** **Fit**, **Fill**, **Fit width**, **Fit height** or **100 %** for the viewer and slideshows: the size button in the top bar (or *More › View size*, or `V`) goes through them, and the choice is remembered. Pinch, pan and swipe still work on top.
- **Settings** (gear): library folders, slideshow speed, *Make Arctolite Photos the default*.
- **Ask Arctolite AI about this photo** in the viewer's ⋯ menu (needs Arctolite AI's Gemma 3 4B model).

### Arctolite Browser ([README](apps/ARCTOLITE_BROWSER.md))
The web like Safari on the iPhone, on Edge's engine. Open it from Home, the dock, the tray or taskbar menu, or `Arctolite.exe --browser`.

- **The bar:** back and forward, the Tabs button, the address pill (page menu, ☆ favorites, touch keyboard, reload), extension buttons, Extensions, Share and Bookmarks. Scrolling down shrinks it to a small pill.
- **Tabs:** a grid of pictures; **tab groups** across the top, **pinned** tabs, **private** tabs, **sleeping** tabs (Settings), *close tabs automatically*, and **Recently closed** (`Ctrl+Shift+T`).
- **Find on page** (`Ctrl+F`), **Downloads** (`Ctrl+J`), **Translate** (page menu), **picture in picture** (a button in the address pill while a video plays), **pull down to reload**.
- **Extensions** (AdGuard, Dark Reader, Enhancer for YouTube, Tampermonkey, uBlock Origin Lite, or any store link), a **built-in ad blocker** and **user scripts**.
- **Dark websites:** off by default; the moon button in the bar turns the built-in mode on (sites with a dark look use it). With the Dark Reader extension installed, the built-in mode stands aside and the moon (or Dark Reader’s own button) has its switch and settings.
- **Settings** (page menu › Browser settings): look, home and new tab pages, search engine, downloads folder, translate language, sleeping tabs and more.
- **Arctolite AI** (page menu): *Ask Arctolite AI about this page*, *Summarise page* and *Translate page with Arctolite AI*.

### Arctolite Music ([README](apps/ARCTOLITE_MUSIC.md))
Your music library like Apple Music: Albums, Artists, Songs, Genres and Playlists from your Music folder (and folders you add), a full-screen
**Now Playing** with **synced lyrics** (`.lrc` files beside the songs, or lyrics in their tags) and **Up Next**, shuffle and repeat, gapless playback,
and media keys. It remembers your queue and position. Now Playing's seek bar and volume use the accent colour. Now Playing always fits its bottom row (lyrics, shuffle, repeat, Up Next). Ogg and Opus need Windows' Web Media Extensions (normally preinstalled). Arctolite AI can
answer "what's playing?".

### Arctolite Notes ([README](apps/ARCTOLITE_NOTES.md))
Tap **+** (`Ctrl+Alt+N`) for a note that saves itself, or open files and folders in a Sublime-style editor: tabs, **Goto Anything** (`Ctrl+P`),
**Command Palette** (`Ctrl+Shift+P`), multiple carets (`Ctrl+D`), find and replace with regular expressions, syntax colours, a minimap and
**hot exit** (unsaved text comes back next time). Select text and right-click (or use the Command Palette) for *Ask Arctolite AI*,
*Improve Writing* and *Translate*. **Check spelling** (on by default since 3.1; Notes' settings) underlines misspelt words in red, with
suggestions on right-click or tap. Big **Undo** and **Redo** buttons sit in the top bar (and float in distraction-free mode). The Dark look is
a neutral near-black, OLED is black. No code folding yet; if the touch keyboard doesn't appear, open it from the taskbar or Arctolite Center.

### Arctolite Reader ([README](apps/ARCTOLITE_READER.md))
A shelf for **PDFs, ePub books, text and Markdown**. Tap the page edges to turn pages, the middle for the bars; **Aa** for **Match app** (the default:
it follows the app's look), Light, Sepia, Dark or OLED, fonts, size, spacing, margins and pages or scroll. **Contents** and **bookmarks** (`Ctrl+T`, `Ctrl+D`), **search** (`Ctrl+F`, PDFs
included unless they're scans), pinch zoom for PDFs. Every book opens where you left off. **Ask Arctolite AI** in the reading bar explains or
asks about the selected text, or asks about or summarises the book; Arctolite AI's PDF citations open here at the cited page.

### Arctolite Calendar ([README](apps/ARCTOLITE_CALENDAR.md))
**Day, Week, Month and Year** views you swipe through, events with repeats, time zones, colours and alerts, **search**, and **subscriptions**
to any `https://` or `webcal://` calendar (Outlook, Google and iCloud publish ICS links). Import and export `.ics`.
**Sky & Earth** (*Calendars › Sky & Earth*, since 3.1) adds layers you switch on one by one: **Holidays** for your country (worked out on the PC
for the US, UK, Canada, Australia, Germany, France, Spain, Mexico and India; many more from Nager.Date), **Moon**, **Sun**, **Planets**,
**Eclipses**, **Meteor showers**, **Seasons**, **Tides** (US coasts, from NOAA) and **Weather history** (climate normals from Open-Meteo). The
**Sky & Earth panel** beside the day view has the day's sun, moon and planets, eclipses, tides, normals and a **Zambretti forecast** from a
barometer (a PC's own barometer works offline; otherwise Open-Meteo's pressure stands in).
Alerts arrive as Windows notifications even when Calendar is closed. Windows' own calendar accounts are usually not available to apps from
outside the Microsoft Store, so subscribe with an ICS link instead. Arctolite AI can read your events ("am I free Friday?") and add one after
you confirm.

### Arctolite Calculator ([README](apps/ARCTOLITE_CALCULATOR.md))
The iPhone calculator: big keys, **scientific keys** on a wide window, memory, a **history tape** you can tap to reuse, and a **unit and currency
converter** (11 categories); switching back from the converter brings the calculator's keys back. Tap the display to copy, swipe it to delete a digit, paste whole sums. It always uses `.` for decimals.

### Arctolite Weather ([README](apps/ARCTOLITE_WEATHER.md))
Swipe between **My Location** and your cities under skies that move with the weather: **hourly** and **10-day** forecasts, **air quality**, UV,
sunrise, wind, rain, feels like, humidity, visibility and pressure, and an animated **radar map** (`M`). Forecasts from Open-Meteo, radar from
RainViewer: no account or key. *Precise location* uses Windows location if you allow it.

### Arctolite Camera ([README](apps/ARCTOLITE_CAMERA.md))
Swipe between **VIDEO**, **PHOTO** and **QR CODE**. Self-timer, grid, the torch as a flash (where the camera has one), mirrored selfies and
camera switching; QR codes and barcodes open links, copy Wi-Fi passwords and more. Shots go to `Pictures\Camera Roll`. Photos come from the
video stream (up to about 1920 px wide). Windows camera access must be on (Settings › Privacy & security › Camera). *Ask AI about this
picture* on the *Photo saved* message (or right-click the last shot) sends it to Arctolite AI.

### Arctolite Clock ([README](apps/ARCTOLITE_CLOCK.md))
**World Clock**, **Alarms**, **Stopwatch** and **Timers**. Alarms and timers ring through Windows notifications even when Clock is closed
(with Snooze and Dismiss); with Clock open they ring full-window with your chosen sound. Windows can't wake a sleeping PC for an alarm, and
your own alarm sounds play only while Clock is open.

### Arctolite Mail ([README](apps/ARCTOLITE_MAIL.md))
A simple inbox for **Gmail, Outlook.com, Yahoo, iCloud and any IMAP account**: All Inboxes, conversations, swipe to archive or flag, a live
inbox while it's open, pictures from the internet blocked until you allow them, formatted writing with attachments and drafts. Add accounts
with an **app password**; *Sign in with Google / Microsoft* needs your own OAuth client ID (Mail settings). There are no Windows notifications
for new mail, and saved drafts reopen as plain text. A message's ⋯ menu has *Summarise this email* and *Draft a reply with Arctolite AI*.

### Arctolite News ([README](apps/ARCTOLITE_NEWS.md))
Follow any site by typing its name, paste a list, pick a **starter pack** or **Popular feeds…** (86 feeds in 9 topics), or import an **OPML**
file or a saved RSS / Atom feed (the picker, or drop it on the window); **Export OPML…** too. Feeds get short, friendly names. Read as magazine cards or a compact list, swipe
for read or *Read later*. Tapping a story opens its page in a new **Browser** tab; its **‹ News** pill brings you back where you
were and closes the tab (*Settings › Open stories in*: Browser or Reader view). Reader view (`R`) shows the full text in a clean reader, and **rules** that hide, star or mark read
stories by keyword. Feeds refresh while News is open. *Ask Arctolite AI about this article* and *Summarise with Arctolite AI* send a story
to Arctolite AI.

### Arctolite Reminders ([README](apps/ARCTOLITE_REMINDERS.md))
Lists and the **Today**, **Scheduled**, **All**, **Flagged** and **Completed** smart lists. Type *Call mom tomorrow at 5pm every week !!* in the
quick-add box and the date, time, repeat and priority are set for you. Subtasks, swipe to complete or flag, and Windows notifications with
*Mark as completed*, even when the app is closed. Arctolite AI can tell you what's due and add a reminder after you confirm.

### Arctolite Whiteboard ([README](apps/ARCTOLITE_WHITEBOARD.md))
An endless board for pen and finger: pressure-sensitive pen, highlighter, eraser, **draw-and-hold shapes**, text, sticky notes and pictures,
palm rejection, pinch zoom and 300 undo steps. New boards are blank. **Pen settings…** sets the pressure curve, tilt shading, barrel-button
erase and palm rejection. Boards save themselves into a gallery. Export PNG, or **Print or save as PDF** (choose
*Microsoft Print to PDF*).

### Arctolite AI ([README](apps/ARCTOLITE_AI.md))
A private AI that runs on your PC in **llama.cpp**, with no account and no cloud. The first time you open it, a setup sheet offers a one-time
download of about 830 MB (llama.cpp and Google's **Gemma 3 1B**) and links to Google's **Gemma Terms of Use** first; downloads resume if
they're interrupted. It needs Windows 10 or 11 (x64 or ARM64) and 8 GB of memory.

- **Pick a model:** tap the model chip in the top bar, or **Settings › Models**. There are **55 models** (since 3.1); the sheet shows the
  ones **Recommended for this PC** first, then every family, each with its size, memory needed, badges and licence. **Large** models (20B+
  or over 12 GB) appear when you switch on **Show large models**. The original five: **Gemma 3 1B** (806 MB) is the fastest; **Gemma 3 4B**
  (2.5 GB, plus 851 MB to look at pictures) and **Qwen3 4B Instruct** (2.5 GB) give much better answers; **Qwen3 4B Thinking** (2.5 GB)
  thinks step by step first; **Qwen3 1.7B** (1.3 GB) is small, with a **Think** switch. Each downloads when you choose it, and the sheet
  warns when your PC has too little free memory. `Ctrl+M` answers just the next question with another model; under an answer you can
  answer again with another model or **compare** two side by side. Your own `.gguf` file works too.
- **Ask:** type in the glass box at the bottom and press Enter. With **web search** on (the globe, or `Ctrl+Shift+S`), it searches Google,
  then DuckDuckGo, Bing, Brave, Startpage, Yahoo and Yandex when a site blocks it or finds too little, reads the top pages at once and writes
  **one answer** with clickable **[1] [2]** citations. The **focus** chip searches News, Academic papers, Reddit, YouTube, Code or Wikipedia
  instead, with a **time** filter. Paste a web address to ask about that page. `Esc` stops an answer; **Continue** carries it on.
- **Offline** (since 3.1): with no connection, or **Never use the internet** on, answers start with *Answering offline* and use what's
  on the PC: sunrise and sunset, the moon, **eclipses seen from a place**, days until a date, units, the **periodic table**, maths. In
  **Settings › Offline features** you can download a **places pack** (GeoNames, about 3 MB) and an **offline Wikipedia** from Kiwix
  (top articles 297 MB, Simple English 530 MB, top million 5.2 GB, everything 14.4 GB); general questions are then answered from it, cited
  as *Offline Wikipedia*.
- **Tools and slash commands:** 47 built-in tools answer first: sums, units, dates, time zones, passwords, QR codes and other tools appear
  **instantly**, and weather, Wikipedia, the dictionary, papers, holidays, earthquakes, packages and more come in as cited sources. Type `/`
  in the empty box (or `Ctrl+/`) to pick one, or write `/weather Lisbon`. Switch tools on or off in **Settings › Tools**; *Market quotes*
  and *IP address lookup* are off until you turn them on.
- **Attach pictures and files:** the paper clip, drag and drop or paste. Up to **4 pictures** (from files, Arctolite Camera or a Windows
  screen snip) are answered by Gemma 3 4B; up to **5 documents** (PDF, Word, Excel, text, Markdown, CSV, web pages) are read on your PC,
  and long ones are summarised part by part. Send without typing for a summary.
- **Your library:** add folders in **Settings › Search my files** and they're indexed in the background (PowerPoint, ePub, email, RTF and
  more are read too). Turn on the **My files** chip to answer from them; a cited PDF opens in Arctolite Reader at the right page.
- **Voice:** **Read aloud** uses Windows' voices (no download), or one of **63 natural Piper voices in 29 languages** (shared with Bible and
  Translate), in **Settings › Speech › Voice**: play a sample, download, pick per language and set the speed. Each shows its licence; most
  are for personal use only. Tap the microphone, or **hold it while you talk**.
  **Voice chat** (`Ctrl+Shift+V`) is a spoken conversation: it answers when you pause, Space interrupts, `M` mutes, "goodbye" or `Esc` ends.
  The wake phrase **"Hey Arctolite"** is optional. Dictation is offline with Vosk on x64; on ARM64 it uses Windows' online speech recognition.
- **Chats:** every chat is saved on this PC; `Ctrl+K` searches all of them. Swipe to pin or delete, touch and hold to rename, file in a folder,
  tag or export (Markdown, Arctolite Notes, PDF). **Private chats** (`Ctrl+Shift+N`) save nothing. Touch and hold a question for **Edit as a new
  branch**. **Presets** (Summarise, Translate to…, Key points…) fill in an instruction for you.
- **Your apps:** ask "am I free Friday afternoon?", "what's due today?", "summarise my unread mail", "find my note about the boiler", "what's new
  in my feeds?" or "what's playing?", and Arctolite AI reads Calendar, Reminders, Mail, Notes, News or Music on this PC. Say "remind me to call
  mum at 6" and it shows a card: **nothing is added until you tap Confirm**. An answer's menu also has **Save to Notes**, **Make a reminder** and
  **Add to calendar**.
- **Quick-ask bar:** `Ctrl+Alt+A` (or another shortcut you choose) opens a small bar at the top of the screen that answers right there;
  `Ctrl+Alt+V` asks about the text or picture on the clipboard. If another program already uses `Ctrl+Alt+A`, pick
  another one for either.
- **Morning briefing and watched topics** (Settings › *Your apps, briefing and topics*): a briefing with the
  weather, today's events, reminders due and top stories at a time you choose (off by default), and up to 20 topics searched every 6 hours,
  daily or weekly with a notification when something new turns up. They run while Arctolite is running.
- **Privacy and speed** (`Ctrl+,`): **Never use the internet**, a **network log** of every request, **delete chats automatically**, **lock**
  with Windows Hello or the app-lock PIN, and an optional **local API** for other programs on this PC (`127.0.0.1`, with a key). **Battery
  saver**, **compact memory** (8K context on 8 GB), **Test speed** (processor or graphics chip), **Fast mode** and **preload on open** are in
  *Performance & battery*.

Small models make mistakes, especially without web search, so **check the sources**. Search sites (Google above all) and YouTube and Reddit
often block programs; Arctolite AI never tries to get around a block and uses the next site or the snippet instead. Arctolite AI 3.1 hasn't
been tested on Windows by the developer yet: please report problems.

### Arctolite Maps ([README](apps/ARCTOLITE_MAPS.md))
Google Maps' own website with big controls around it. Type a place, an address or coordinates in the **search bar** (`Ctrl+F` or `/`), or tap
**Home**, **Work**, **My location** or **Saved**. The round buttons on the right zoom, find you, change **layers** (Map, Satellite, Terrain, plus
Traffic, Transit or Cycling), open **Street View** and **save** the place (★, `Ctrl+S`). **Directions** (`Ctrl+D`): pick From and To (From starts
as My location), Drive, Walk, Transit or Bike, and Google's route planner opens. When Google asks about cookies, answer it yourself (or tap
**Reject all** above the map). *My location* needs Windows location on for desktop apps. While a sheet or the suggestions are open the map
shows as a still picture. No account or key: Google's terms apply.

### Arctolite Messages ([README](apps/ARCTOLITE_MESSAGES.md))
Your phone's texts, Android or iPhone, through **Microsoft Phone Link**. First set up Phone Link with your phone; Messages' setup screen checks it's
installed, paired, synced and running. Then tap a conversation to read it, type in the box at the bottom and press **Enter** (or the send button):
Messages opens Phone Link in the background, sends it there and checks it arrived. **Swipe right** to mark read or unread, **left** to pin or hide
(hiding never deletes anything on the phone); `Ctrl+N` starts a new message to a contact or number. If sending fails, your text is on the clipboard
and **Open in Phone Link** finishes the job. Unofficial: a Phone Link update can break it until Messages is updated. Text only; read marks stay
on the PC. **iPhone:** Phone Link doesn't keep iPhone texts in a file, so Messages reads them from Phone Link's window while Messages is open
(keep Phone Link on its Messages page); it only has messages from while the iPhone was connected, no group conversations and no media.
If a phone doesn't show, **Diagnostics…** (settings menu or setup screen) has **Copy diagnostics** (no message text, numbers or names).

### Arctolite Podcasts ([README](apps/ARCTOLITE_PODCASTS.md))
**Discover** shows the top shows for your country; search the directory, or paste a feed address. Open a show and tap **Follow**: its new
episodes arrive in **Library** (with a badge) and **Listen Now**. Tap an episode to play; the mini player opens **Now Playing** with speed
(0.5×–3×, `Ctrl+.`), back 15 / forward 30 (`Ctrl+←` / `Ctrl+→`), a **sleep timer**, **chapters** and **Up Next**. **Download** an episode for
offline listening, or let each show download its newest ones on Wi-Fi, within a storage limit (Downloads tab). **Import Subscriptions (OPML)** from your old
podcast app in the **⋯** menu. Text uses the normal colours, with the shared accent only for highlights. Search and charts use Apple's public directory; feeds and audio come from each show's own host.

### Arctolite Translate ([README](apps/ARCTOLITE_TRANSLATE.md))
Offline translation on your PC with Firefox's engine. The first time, open **Languages** and download the ones you need (36–120 MB each;
English is built in). **Translate:** pick the two languages (or *Detect language*) and type; the translation appears as you go. Speak, copy,
share, ★ save, dictate with the microphone, or **Translate a photo**. **Conversation:** each person gets half the screen; tap your microphone,
speak, and it's translated and read aloud in the other language. *Face to face* turns the far half upside down; *Automatic turns* keeps it
going hands-free. When a language isn't downloaded yet, a **Download** button (size, progress, cancel) appears right in the text tab and in
Conversation's bubbles and bar. A **voice** is picked for each language automatically; tap **Voice** on a language in *Languages* to choose a
natural voice (sample, download, speed) or a Windows one. Listening is offline with Vosk on x64 PCs for 18 languages plus English (a speech model per language); otherwise it uses
Windows speech recognition, which needs *Online speech recognition* on and the language's speech pack. Two non-English languages are
translated through English. If a translation can't be made (a language not downloaded, the engine failing), the result box is cleared and
Translate says what went wrong; the greyed *Translation* hint only shows while nothing is typed.

### Arctolite Voice Memos ([README](apps/ARCTOLITE_MEMOS.md))
Tap the **big red button** (`Ctrl+R`) to record, again to stop; it's saved and named with the date and time. Tap a recording to play it: drag on
the waveform, skip 15 seconds (`←` / `→`), and open **Options** for speed, **Skip Silence** and **Enhance Recording**. **Trim:** drag the yellow
handles, then **Trim** (keep the middle) or **Delete** (cut it out); the original waits in **Recently Deleted** for 30 days. Rename (`F2`),
duplicate, copy the file or save a copy. With Arctolite AI's offline speech installed (x64), **Transcribe** makes searchable text. Recordings are
files in `Documents\Arctolite Voice Memos`. If nothing records, check *Settings › Privacy & security › Microphone*.

### Arctolite Bible ([README](apps/ARCTOLITE_BIBLE.md))
Download a translation the first time (about 10 MB each, once; then everything is offline). **Read:** tap the book and chapter, or type *John 3:16*
(`Ctrl+G`); swipe or `←` / `→` for the next chapter. Tap verses to **highlight**, write a **note**, **bookmark**, **copy**, **compare**, make a
**picture** or **listen**. **Today** has the Verse of the Day. **Search** (`Ctrl+F`) finds every verse with all your words (*"quotes"* for a phrase).
**Plans:** start *The Bible in a Year*, *New Testament in 90 Days* or *Psalms & Proverbs in 31 Days*, tick days off and set a **daily reminder**
(allow notifications for Arctolite Bible in Windows Settings › System › Notifications). **Notes** lists your highlights, notes and bookmarks and
exports them as Markdown. **Select words:** drag with the mouse or pen, or press and hold a word and drag, then **Copy** or **Share** (with the
reference, like *John 3:16 (KJV)*), highlight or note. **Translations:** 44 to download (20 English, 24 other languages), all public domain or
openly licensed; the **ESV** online with your own free key from api.esv.org; NKJV, NIV, NLT and other copyrighted versions open on
BibleGateway or YouVersion. The full list is in the README. **Import EPUB…** (in *Translations*, since 3.1) reads a Bible you own as an EPUB
(an NKJV you bought, for example): a preview shows what was found, then it works like any other translation. EPUBs with DRM can't be read.
**Reading voice…** in the menu picks a natural or Windows voice per language, with speed.

### Arctolite Almanac ([README](apps/ARCTOLITE_ALMANAC.md))
**Today** shows the Moon as it looks from your place, its phase, rise and set, and the Sun's day with every twilight and the golden hours; step
through days with ‹ ›, a swipe or `←` / `→` (`T` for today). **Calendar** is a month of moons with full moon names; **Eclipses** lists every
eclipse for 20 years and whether you'll see it (filter to *visible from here*); **Sky** has the planets tonight, seasons, full moons and meteor
showers. The place is Arctolite Weather's; tap the place to search a town or **Use My Location**. Everything is computed on your PC. Never look at
the Sun without certified eclipse glasses.

### Arctolite Edges ([README](apps/ARCTOLITE_EDGES.md))
Edge handles, drawn gestures, a floating Assist button, the Orbit menu, an on-screen keyboard, dictation, handwriting and screen recording, over
every app. See *Arctolite Edges* below.

## Arctolite Edges

Arctolite Edges runs inside Arctolite whenever Arctolite runs. Open its settings from its tile on Home (or `Arctolite.exe --edges`): pages for
Edges, Gestures, Assist and Orbit, plus Keyboard, Dictation, Text-field helper, Handwriting and Screen recording.

- **Edge handles** are thin, see-through bars just inside the screen edge. Out of the box there's one on each side:

  | Gesture | Right edge | Left edge |
  |---|---|---|
  | Swipe in | On-screen keyboard | Back |
  | Swipe in and hold | Dictation | Previous app |
  | Long swipe in | Gesture pad | Task View |
  | Slide up / down along it | Volume up / down | Brightness up / down |
  | Double-tap | Screenshot | Show desktop |
  | Touch and hold | Orbit | Orbit |
  | Two-finger swipe | Task View | Arctolite |

  Add up to 16 handles on any edge and display, and change any gesture's action in the big action picker. While you swipe, a label says what will
  happen; slide back to the edge to cancel. Handles hide in full-screen apps and games and while the launcher is open.
- **Draw a gesture** starting on a handle (or on the gesture pad): **C** Calendar, **M** Maps, **W** Weather, **S** search, a **circle** Orbit,
  a **zigzag** a screenshot, **^** Task View, **V** the desktop, **>** / **<** next / previous track, a **tick** play / pause, **X** close the
  window. *Record your own* by drawing it three times; *Try it* shows what a drawing is recognised as.
- **Assist** is a floating glass button, **off until you switch it on** (the **Assist** tile on Home opens its settings, Edges › Assist: switch it on or off, choose which actions go on which page of its menu, add or remove pages): drag it
  to a side, tap it for a menu of actions (swipe with one or two fingers, or scroll with two fingers on the touchpad, for its other pages), touch
  and hold it for Orbit. It fades when idle, and stays above the launcher.
- **Orbit** is a ring of actions around your fingertip: touch and hold a handle or Assist and slide to a slice, or press `Ctrl+Alt+O` and tap one.
- **On-screen keyboard:** swipe in from the right edge (or let it appear in text fields). Hold a key for accents, swipe down on a key for its
  small character, drag on the space bar to move the cursor, double-tap ⇧ for caps lock. The layout key switches between your Windows input languages; the keyboard can be docked, floating or split.
  Recent copies sit above the keys: tap one to paste.
- **Dictation:** swipe in and hold on the right edge, or tap 🎤 beside a text field. Speak; each phrase is typed when you pause. Say *comma*,
  *period*, *new line*, *delete that* or *stop listening*. On x64 it downloads Arctolite AI's English speech model once, then works offline.
- **Text-field helper:** the small 🎤 / ✍ chip beside the field you're in (on by default on touchscreen PCs; Edges › Text-field helper).
- **Handwriting:** tap ✍. Write; the best guess is typed after a short pause, or tap a suggestion. Scratch out to erase, a line right for a
  space, left for backspace, ↵ for Enter.
- **Screen recording:** press `Ctrl+Alt+R` (or tap **Record** in Arctolite Center), choose **Screen**, **Window** or **Region** and whether to
  record sound and your microphone, and wait for 3-2-1. The small floating control pauses, mutes the mic and stops; press `Ctrl+Alt+R` again
  to stop too. The video lands in `Videos\Captures`, and a notification offers **Open**, **Show in folder** and **Share**.
- **Arctolite Center's capture button** can be Screenshot, Screen recording, Both or Automatic (*Arctolite Center settings › Capture button*).
- Windows doesn't let other apps send keys to apps running **as administrator**, so none of this can type into them. If Windows' own edge swipes
  fire too, Edges › Help explains how to turn them off.

## File Explorer button

- A button just left of the search bar, on every page, opens Arctolite Files (or Windows' File Explorer, if you turn Arctolite Files off).
- Touch and hold it (or right-click) to change where it opens: This PC, Home, Desktop, Documents, Downloads, Pictures, Music, Videos, OneDrive, Recycle Bin, Network, or any folder you choose.
- You can also change this in Settings › Appearance.

## Uninstalling

- Settings › General › **Uninstall Arctolite**. You choose whether to keep your settings.
- Separate app copies or Arctolite Home left over from 2.x can be removed from Windows Settings › Apps (or with the one-time offer after upgrading).
- If Arctolite was never installed (run straight from Downloads), it removes its shortcuts and startup entry, then shows the exe in File Explorer so you can delete it.

## Smart folders

- **The Arctolite apps** sit as loose tiles at the start of page 1, in alphabetical order; your other tiles follow them (onto page 2 when page 1 is full). A newly added Arctolite app takes its alphabetical place by itself, once; one you move elsewhere stays there. Updating from 3.3 or earlier dissolves the Media, Productivity, Internet, Reference and Utilities folders Arctolite made (anything of yours you'd put in one stays, loose, where it was); folders you made are never touched. Arctolite comes back on the page you left and reopens the folder you opened an app from.
- **Make a folder:** touch and hold (or click and hold) an app until it lifts, then drag it onto another app and hold it there: a ring shows the folder forming, and when the app grows, let go to make a folder of the two (named after their shared category, else "Folder"). Drop onto a folder to add the app to it; drop anywhere else to move it.
- Smart folders fill themselves and stay current: *Recently added*, *Recently used*, *Most used*, *Favorites*, or any category such as Games or Development.
- Add one from the background menu or the edit-mode bar (**Smart folder**).
- The apps inside also stay on their own pages. You can't drag apps into a smart folder.

## Recent files and quick actions

- Touch and hold, or right-click, an app to see its **recent files**.
- Some apps also show **quick actions**:
  - **Edge, Chrome, Brave and Firefox:** New window and New private window.
  - **VS Code:** New window.
  - **Terminal:** New window.
  - **File Explorer:** Downloads, Documents, Pictures and Desktop.
- You can turn this off in Settings › Application management.

## Window switcher

- Shows every open window with a **live preview**.
- Arctolite's own app windows (Notes, Browser…) are listed too, and it opens over them when they're full screen.
- Tap one to switch to it, tap × or swipe it up (a quick flick is enough) to close it, and press Esc to go back.
- **Split the screen:** drag a preview onto the left or right side of the screen. It snaps to that half, then you pick the window for the other half.
- **Ways to open it:**
  - **Ctrl+Alt+W** from anywhere.
  - The button at the end of the dock.
  - **Three fingers up** on the touchpad.
  - **Ctrl+Tab** inside the launcher.
  - `Arctolite.exe --windows`.
- Change the shortcut in Settings › Keyboard shortcuts.

## Taskbar and Start menu

- First run asks to **Pin to taskbar** and **Add to Start menu**. Both are on by default.
- If you've already done first run, Arctolite asks once the next time it opens.
- **Start menu:** Arctolite adds its own shortcut, so it appears under All apps and in Start search.
- **Taskbar:** Windows only lets you pin apps yourself. Arctolite shows a small guide above the taskbar. Right-click (or press and hold) the Arctolite icon and choose *Pin to taskbar*. The guide sees the pin and closes itself.
- Both can also be set later in Settings › Startup behavior.

## Touchpad and mouse

- **Two-finger swipe sideways:** move between pages. The pages follow your fingers.
- **Three or four fingers:** sideways changes page, down opens search, up opens the window switcher (up again closes the launcher). Windows also uses three-finger swipes by default. To give them to Arctolite, go to Windows Settings › Bluetooth & devices › Touchpad › Three-finger gestures and set Swipes to **Nothing**.
- **Scroll up/down or the mouse wheel:** one page per swipe.
- **Pinch on the touchpad, or Ctrl + wheel:** resize icons.

## Choosing what's on Home

- On first run, pick **All my apps** or **Start empty**.
- Change it later in Settings › Application management › Home screen.
- **Start over** rebuilds Home either way, and Undo works.
- Newly installed apps can go straight to Home, or show a notice with an *Add to Home* button.

## Choose your apps

- On the intro's last page (or, if you skipped it, after the welcome screen), **Choose your apps** shows every built-in app as a big tile, grouped by category and all ticked. Tap a tile to untick
  it, or use **Select all** / **Select none**; the count shows what you've picked. Tap **Continue**.
- Ticked apps get a tile on Home and show up in search and the dock. Unticked apps are still built in, just out of the way: they still open from
  their links, notifications and switches (`Arctolite.exe --maps`).
- Change your mind in Settings › Application management › **Choose Arctolite apps** (or `Arctolite.exe --choose-apps`), where hidden
  apps also open with one tap. An **Arctolite Apps** tile left on Home by an earlier version opens this too.
- When an update brings new apps, a small **New apps** prompt offers them once (ticked); nothing is added to Home by itself.

## Adding apps

- The **+** button at the top asks what to add: **Add a widget** (the default) opens the widget gallery; **Add an app** opens a grid of every app that isn't on Home yet. Tap several, then press Add.
- That grid also has **Browse for a program…** and **Website, folder or other…**.
- You can also drop files or folders onto the launcher.
- Other places to add apps: the background menu, edit mode (**Apps**), and the menu on a search result (*Add to Home*).

## Keyboard shortcuts

These work from anywhere in Windows while Arctolite is running. Each can be changed where it's set up.

| Keys | Does | Change it in |
|---|---|---|
| `Ctrl+Alt+Space` | Open or close the launcher | Settings › Keyboard shortcuts |
| `Ctrl+Alt+W` | Window switcher | Settings › Keyboard shortcuts |
| `Ctrl+Alt+C` | Arctolite Center | Settings › Keyboard shortcuts |
| `Ctrl+Alt+A` | Arctolite AI's quick-ask bar | Arctolite AI › Settings › Your apps, briefing and topics |
| `Ctrl+Alt+V` | Ask Arctolite AI about the clipboard | Arctolite AI › Settings › Your apps, briefing and topics |
| `Ctrl+Alt+O` | Orbit at the mouse pointer (Arctolite Edges) | Edges › Orbit |
| `Ctrl+Alt+R` | Start or stop a screen recording (Arctolite Edges) | Edges › Screen recording |

Inside the launcher: type to search, `Ctrl+Tab` for the window switcher, `Esc` to close. Each app's own shortcuts are in its README.

## Updating

Just open the newer `Arctolite.exe` (for example from Downloads): it updates every app at once. It closes the running copy, installs itself over the installed one, and starts again. Your shortcuts, startup setting, apps, layout and settings are all kept, and there's no need to uninstall. Opening an older or identical exe simply opens your installed Arctolite. The optional update check is in Settings › Advanced.

## Staying on the taskbar

Arctolite keeps a button on the Windows taskbar. When you switch to another app (say, Netflix), it tucks away to the taskbar instead of disappearing; click its taskbar button to bring it back. At sign-in it waits there too.

To quit completely, tap the **X** in the top bar (or Exit in the notification-area icon's menu). If you'd rather the X just tucked Arctolite away, turn off Settings › General › *The X button quits Arctolite*. You can turn this off in Settings › General › Taskbar.

## Version history

- **3.1.0:** an intro with live settings on every page (Home, Widgets, Edges and each handle's actions, Assist & Orbit, Center, Looks, *Choose your apps*); setup only asks what the intro didn't cover; one look for every app; the Arctolite folders first on page 1, then A-Files and A-AI, A-Browser in Utilities; Arctolite shows again when an app closes; Center and the window switcher over Arctolite's full-screen apps; A-Assist opens Assist's settings; flat Material-style icons; Arctolite AI with 55 models and offline features (offline tools, places pack, offline Wikipedia); 63 natural voices for Bible, Translate and AI; Bible EPUB import; Translate inline downloads; Calendar Sky & Earth layers and panel; Photos view sizes, Music accent sliders, Notes dark editor with Undo/Redo and spell check on, Reader *Match app*, News stories in A-Browser.
- **3.0.1:** fixed Arctolite not starting ("Cannot set a property on object '#FFFFFFFF'…").
- **3.0.0:** Arctolite Launch is now **Arctolite**, one `Arctolite.exe` (x64, ARM64) with every app built in; the separate app exes, Arctolite Home and its app manager are retired (*Choose your apps* stays); opening it takes over from an installed Arctolite and offers once to remove the old single apps and Home; Frosted, Gray and the see-through blur background removed: Light, Dark and OLED black, matching Windows by default; start-up safety (frozen copies ended on open, safe-mode restart after a hang, `--safe`, a launcher off screen brought back, start-up steps in the log).
- **2.5.1:** a start that didn't reach the screen is shown the safe way; `--safe`; start-up errors in the log.
- **2.5.0:** clear, colourless Frosted with *Blur strength* and *Frost* shared by every app; Arctolite blue accent; every app opens full screen with window buttons at the top right (remembered per app); new 3D icons with an A badge; modern scroll bars; the Arctolite apps in smart folders on page 1 with A- labels, A-Center and A-Assist; centred search bar; remembers the page and folder; see-through blur background; dark notes; widget customize sheet; illustrated intro; Bible 1.1 (44 translations, ESV online, select words), Messages 1.1 (iPhone through Phone Link, diagnostics), News 1.3 (popular feeds, feed-file import), Whiteboard 1.2 (pen settings), Edges 1.1 (Assist off by default, paging); fixes in Music, Notes, Reader, Calculator, Podcasts and Translate. Every app's minor version up by one.
- **2.4.0:** 8 new apps: Maps, Messages, Podcasts, Translate, Voice Memos, Bible, Almanac and Edges (edge handles, drawn gestures, Assist, Orbit, on-screen keyboard, dictation, text-field helper, handwriting, screen recording and a Record button in Arctolite Center); Arctolite Home is the Arctolite app manager (Arctolite Apps: install, update and remove apps from GitHub releases); *Choose your apps* in Arctolite Launch; Arctolite AI 2.2.0.
- **2.3.2:** see-through icon glass; bigger app symbols with a stronger shadow.
- **2.3.1:** bigger app symbols; Native icon shape by default; frosted blue note widget; more room between widgets; Frosted fixed and made every app's default, with a *Frosted blur* option.
- **2.3.0:** new aurora icons for every app; five looks (Frosted, Light, Gray, Dark, OLED black); Arctolite AI 2.1 made for touch; sideways scrolling with touch and touchpads; open full screen right after sign-in.
- **2.2.0:** Arctolite AI 2.0 (five models with pictures and thinking, 45 built-in tools, focus modes, search my files, voice chat, private chats, battery saver, lock, local API; reads and adds to Calendar, Reminders and Notes after you confirm); *Ask Arctolite AI* in Browser, Reader, Mail, News, Notes, Files, Photos and Camera; quick-ask bar, Spotlight answers, morning briefing and watched topics.
- **2.1.0:** Arctolite AI.
- **2.0.0:** LaunchGlass is now **Arctolite Launch** (Glass Home: **Arctolite Home**; Glass Center: **Arctolite Center**), moving settings and backups over by itself; every Arctolite app on Home; 12 new apps (Music, Notes, Reader, Calendar, Calculator, Weather, Camera, Clock, Mail, News, Reminders, Whiteboard); Spotlight-style search with answers, conversions, currency, Settings pages and files; App Library; custom icons and icon packs; hide and lock apps with Windows Hello or a PIN; System Monitor, Bluetooth Batteries, Countdown, Rainmeter Skin and Windows Widgets widgets; Arctolite Files 1.3.0 (tabs, columns, tags, folder sizes, instant search, tools, undo), Player 1.4.0 (gestures, resume, chapters, Skip intro, Up next, equalizer, subtitle downloads), Photos 1.3.0 (HEIC/AVIF/JPEG XL/RAW, Live Photos, compare), Browser 1.3.0 (find, downloads, translate, picture in picture, tab groups, pinned and sleeping tabs).
- **1.21.0:** plate glass slider; squircle Glass at 0 = no glass; dock Grow hover (default); smaller page dots with an opacity slider; no glass flash after swiping pages.
- **1.20.0:** glass tint down to zero; hover effects for the dock (Magnify, Lift) and Home icons (Grow, Lift, Glow); glass page dots with style and size; space between widgets; This PC as an icon.
- **1.19.0:** apps stay centred with extra columns on a side without widgets; surface opacity for the flat look; small Store logos enlarged.
- **1.18.0:** flat (no glass) look; apps use the space of a side without widgets (or keep space on both sides).
- **1.17.0:** symbol size for every icon shape; sharper icons (enlarged and sharpened, big Store logos).
- **1.16.0:** window buttons (full screen, minimize, maximize, close) in Arctolite Browser, Photos and Player; double-tap for full screen; hide extension buttons; tab count on the Tabs button; Store icons lose Windows' accent square; see-through glass app icons.
- **1.15.0:** Arctolite Browser on Home and in the dock; its bar at the top with extension buttons, a favorites star and a keyboard button; bar looks, home and new tab pages, fading scroll bars; Store icons without Windows' accent square; gray calendar.
- **1.14.0:** Arctolite Browser (Safari-style, extensions, ad blocker, user scripts).
- **1.13.0:** Arctolite Home (Arctolite Launch without the Arctolite apps); OLED black background; invert text color; resize the window bar by dragging; Now Playing without color, art on the side, just buttons when idle; plain glass buttons in Arctolite Files and Arctolite Player.
- **1.12.0:** edit mode for the top bar and widgets (drag, remove, add back); window bar on any edge; first-setup choices for widgets, time and the window bar; widget spacing; white and black notes; Arctolite Player in Now Playing; clean empty Now Playing; dock icons match Home; Open with for Arctolite Photos and Arctolite Player; animated WebP and a close button in Arctolite Photos; Arctolite Files Dark, OLED, Light and Glass looks with solid menus.
- **1.11.0:** Arctolite Photos; smaller widgets on both sides with the apps centred; top bar fits everything; Arctolite Player sound fixed; names keep wrapping with many rows.
- **1.10.0:** touch color picker; fill empty spaces and reset layout; widgets beside the dock; Arctolite Player settings, default player, more audio formats, controls fade after 5 s.
- **1.9.0:** Arctolite Player.
- **1.8.0:** accent color under Liquid glass; clear-glass icons and symbol size; names on up to three lines; system tray button; the X quits; calendar buttons only; Arctolite Files full screen; grid fits with more rows.
- **1.7.0:** iOS-style widgets: sizes, left or right, any page; Sticky Note, Now Playing and 8 more; calendar color; weather connection fixes.
- **1.6.1:** Inter built in for the iOS look on every PC.
- **1.6.0:** glass icons; choose what goes on Home with checkboxes; wrapped or hidden app names; silver gradient; iOS fonts; city search fixed.
- **1.5.0:** iOS-style squircle icons filled with each icon's main colour; calendar and weather widgets.
- **1.4.1:** Arctolite Files as its own separate exe.
- **1.4.0:** Arctolite Files (touch file manager with optional two panes); slide along the bottom pill to switch apps; drag a window preview to a side to split the screen; battery, network, rotation lock and touch keyboard in Arctolite Center.
- **1.3.0:** edge panels that fade away; scroll at the top or bottom edge; home swipes for Arctolite Center and windows.
- **1.2.0:** Arctolite Center.
- **1.1.0:** liquid glass; dock with stacks, recent apps and magnification; window bar with snap layouts and groups; window switcher; smart folders; recent files and quick actions; drag and drop; Quick customize; sound and brightness panels; File Explorer button; taskbar button; update by opening a newer exe.
- **1.0.0:** first release.

## Data

- **Arctolite:** `%LOCALAPPDATA%\ArctoliteLaunch` (the folder keeps its 2.x name): `settings.json`, `layout.json`,
  `userdata.json` (atomic writes with `.bak` copies), `Backups\` (daily snapshots and exports), `IconCache\`, `CustomIcons\`, `Logs\`
  (`arctolite.log`), `currency-rates.json`. Files, Player, Photos and Browser keep their settings here too.
- **Arctolite apps:** `%LOCALAPPDATA%\Arctolite\<App>` (Music, Notes, Reader, Calendar, Calculator, Weather, Camera, Clock, Mail, News,
  Reminders, Whiteboard, AI, Maps, Messages, Podcasts, Translate, Memos, Bible, Almanac, Edges). Voice Memos' recordings are in
  `Documents\Arctolite Voice Memos`; screen recordings in `Videos\Captures`.
- Nothing is sent anywhere except what a feature you use needs (your mail, feeds, weather, subscribed calendars, currency rates, web searches,
  and Arctolite AI's searches, the pages it reads, its tools' lookups and the downloads you choose; its model runs on your PC; Google Maps' website
  in Maps; podcast searches, feeds and episodes; Translate's languages and speech models and Bible's texts when you download them; GitHub's latest
  release if you turn on the update check). Messages reads Phone Link's store on this PC and sends through Phone Link.
  See `THIRD-PARTY-NOTICES.md` for every service.

## Build

Requires the .NET 10 SDK. `./build.sh` runs the unit tests and publishes Arctolite (with all 25 apps) for x64 and ARM64 to
`dist/arctolite-win-x64/Arctolite.exe` and `dist/arctolite-win-arm64/Arctolite.exe`. `dotnet run --project tools/IconGen` regenerates the app icons and README banners.
`installer/Arctolite.iss` builds an optional classic installer for Arctolite with Inno Setup on Windows.

## Project layout

- `src/Arctolite.Core`: platform-independent logic (layout engine, search, settings, persistence, and the apps' logic such as
  ICS, repeats, quick add, feeds and mail threading), unit-tested in `tests/`.
- `src/ArctoliteLaunch/Platform`: Win32/COM interop (shell, audio, touch keyboard).
- `src/ArctoliteLaunch/Services`: discovery, icons and icon packs, app lock, launching, hotkey/hot corner/posture, tray,
  installer and the 2.x takeover, the app picker rules (`AppManager/`), power, system status, wallpaper processing, data.
- `src/ArctoliteLaunch/UI` + `ViewModels`: views, gestures, animation, settings, sheets; `UI/Apps/<App>`, `UI/Files`, `UI/Player`,
  `UI/Photos` and `UI/Browser` are the apps.
- `src/ArctoliteLaunch` builds `Arctolite.exe` (the folder keeps its 2.x name).

## Technology note
The spec asked for WinUI 3. WinUI 3's XAML compiler only runs on Windows, and this project was built
on a Mac, so it uses WPF on .NET 10 instead. WPF is also GPU-accelerated, has native touch and pen
input, and supports per-monitor DPI and Mica/Acrylic. Porting the UI layer to WinUI 3 later would keep
Core and most of Services unchanged.
