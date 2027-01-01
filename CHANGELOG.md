# Changelog

All notable changes to Arctolite (called LaunchGlass up to 1.21.0, and Arctolite Launch from 2.0 to 2.5). Versions follow [Semantic Versioning](https://semver.org). Since 3.0 Arctolite is one exe with every app built in, so there's one version for everything; up to 2.5 the version of an entry was Arctolite Launch's and Arctolite Home's, and each app's own version is given with its changes.

## [3.22.5] - 2027-01-01

### Fixed
- **Parakeet 0.6B, the larger "Accurate" speech recognition model, couldn't be downloaded any more.** As with the HD voices, its publisher had replaced the archive. Its files now come one by one from addresses whose content can't change (661 MB instead of 482, with nothing to unpack). A model downloaded earlier keeps working and isn't fetched again.

## [3.22.4] - 2027-01-01

### Fixed
- **The Natural HD voices (Kokoro) couldn't be downloaded any more.** Their publisher replaced the archive on December 26, so every new download failed its integrity check. They now come file by file from an address whose content can't change, and only the files that are used are fetched (366 MB instead of 350 MB, with nothing to unpack). A stopped download goes on where it was. Voices downloaded earlier keep working and aren't fetched again.

## [3.22.3] - 2026-12-27

### Added
- Settings › About has a Credits section: "created by burnSYMBOL.com".

## [3.22.2] - 2026-12-09
Quieter in the background, and a smoother Settings.

### Fixed
- **Settings lagged.** Its accent page shows a moving preview for every animation and colourway, and those weren't counted by Calm busy screens. They are now, so Settings holds still while it's open, with the same colours.
- **Frosted-glass check.** The check that keeps frosted glass lined up ran 30 times a second for as long as Home showed, even with nothing moving. After half a second of stillness it now checks 4 times a second, and goes back to 30 the moment you touch, click, scroll or something moves.
- **Less work in the background** (fans spinning up while Arctolite runs):
  - **Covered windows:** glows in a window covered by other windows (Home waiting behind an app you opened) stand still instead of turning 30 times a second unseen. Before, only minimised or hidden windows stopped them.
  - **Mouse:** the touch monitor no longer receives every mouse movement on the PC. It only watches the mouse while the Arctolite keyboard's auto-open needs it (off by default). Touch health doesn't run at all on PCs without a touchscreen or pen.
  - **Top-edge scroll:** the top-edge scroll hook passes plain mouse moves on at once, unread.
  - **Edges:** Edges checks that its handles are on top every 5 s instead of every second, and asks Windows which window is under each handle only every 15 s (that question wakes other apps). It doesn't check at all while the screen is off, the PC is locked or Arctolite rests in efficiency mode. Switching apps still raises the handles at once, and Orbit keeps itself on top while it's open.
  - **Text-field helper:** the text-field helper (the mic and pen chip beside text fields) is off by default, because it follows focus across every app on the PC. Turn it on in Edges › Text-field helper.

## [3.22.1] - 2026-12-09

### Added
- **Calm busy screens** (Appearance › Accent glow, on by default). While a screen shows more than six glowing controls at once (a settings menu, the Player's settings, Arctolite's own Settings), the accent and every glow hold still while it's open. The colours and glows look the same; only the motion stops, and it comes back when you close the screen. Before, every glow and the accent gradient there were repainted 30 times a second, which made those menus, and everything else in Arctolite, lag.
- **Keep the accent and glow still** (Appearance › Accent glow, off by default). The accent gradient and every glow keep their colours but never move, everywhere. The smoothest choice for slower PCs.

## [3.22.0] - 2026-12-09
Arctolite Player: steadier video, and a frame rate counter to check it.

### Added
- **Smooth video** (Player settings, on by default). While a video plays, Arctolite's animations hold still everywhere, so nothing competes with the video's frames for the UI thread all of Arctolite's windows share:
  - The accent animation's flowing gradient is painted once and stays: same colours, no flow. Before, it repainted the Player's own seek and volume bars 30 times a second, forcing them to be redrawn over the video every time.
  - Every accent glow in every window stands still, with the same look.
  - A video, slideshow or moving-gradient wallpaper behind the launcher pauses.
  
  Everything moves again the moment no video plays. Switch it off to keep the animations running during video.
- **Frame rate counter** (Player settings, or Ctrl+Shift+F). Top left over the video, updated every second, it shows:
  - the video's own frame rate;
  - the frames that actually reached the screen;
  - how often the screen was drawn;
  - dropped frames in the last second, counting both the decoder's and the ones replaced before the screen took them, plus the total for this video.
  
  It's green when playback keeps up and amber when it falls behind.

### Fixed
- **Player: a playing video, even a muted one, keeps Arctolite out of efficiency mode**, so Windows never throttles it mid-video.

## [3.21.6] - 2026-12-09

### Fixed
- **Player: a video you open plays at once, from where you stopped.** It used to come up paused. Opening a file now plays it and picks up where you left off:
  - **Ignoring the opening double-click.** The second click or tap of the double-click that opened the file landed on the video as the window appeared, and a tap on the video pauses since 3.21.5. Clicks and taps in the first 0.8 s after opening are now ignored.
  - **Clearing leftover pauses.** Nothing from before can pause the new file: an earlier video's paused "let go while hidden" state waiting to be restored, or a reopen's "start paused".
  - **A safety net.** If an opened file still comes up paused in its first 5 seconds without you pausing it, it plays (and the log notes it).

## [3.21.5] - 2026-12-09

### Changed
- **Player: a tap on the video plays or pauses**, like a mouse click, and shows the controls so you can see which. It waits a moment in case it's the first half of a double tap, so double tap (skip on the sides, full screen in the middle) still works. Picture-in-picture is unchanged: a tap shows or hides its controls.

### Fixed
- **Player: fewer dropped frames.**
  - **Three frame buffers instead of one.** VLC decodes into a free buffer while the UI copies the newest finished one, so neither waits for the other. Before, one buffer under one lock meant the UI thread waited while VLC converted the next frame, and VLC waited while the UI copied, so each side's slow moment became the other's dropped frame.
  - **No wider than your screen.** Pictures are decoded no wider than your widest screen (between 1280 and 2560 pixels). A wider picture was converted and copied every frame only to be scaled down again on screen.

## [3.21.4] - 2026-12-09

### Fixed
- **Player: the controls stayed on screen until you clicked away.** A mouse pointer over the bars kept them up even when it was only resting there (after choosing a video, it was left on Open). Now only a pointer that moved in the last 1.5 s keeps them, so they fade after the set time (5 s by default) once a video plays.

## [3.21.3] - 2026-12-09

### Fixed
- **Dragging the Volume or Brightness slider from Orbit opened the weather widget's menu.** The launcher re-raises itself, so it could end up above the slider card. You still saw the card through the launcher's glass, but the drag went to the widget underneath as a touch-and-hold. While the card is open it now keeps itself above every window, the launcher included, and Edges raises it as soon as it opens.
- **"Couldn't update the installed copy: access to the path is denied", then the downloaded copy started instead.** Updating renamed the installed Arctolite.exe to Arctolite.exe.old, overwriting the .old of the update before. When that file was still in use (a leftover process from that version, or antivirus scanning it), Windows refused. Now:
  - earlier updates' leftovers are deleted where possible;
  - a fresh name is used when the old one is still taken;
  - each step is retried for a few seconds while antivirus checks the new copy;
  - the installed version is put back if the swap fails halfway.
  
  If it still can't update, the message says plainly that the new version runs this time from where you opened it, with all your settings, and how to try again.

## [3.21.2] - 2026-12-09

### Fixed
- **Orbit takes precedence while it's open.** The tap that closed Orbit, or chose a slice, also clicked whatever was underneath, such as a widget or the calendar's edit button. Windows sends the mouse click it makes from a touch a moment after the finger lifts, and Orbit had already let input through. Orbit now keeps catching (and ignoring) everything for a third of a second while it fades, then closes for certain. It also stays above every other window while it's open, the launcher and the edge handles included.
- **Weather widget: a tap or click does nothing.** Its location is in its right-click / touch-and-hold menu (Weather location…).
- **Player: the controls were choppy over a playing video again in 3.21.1.** While a video plays, the top bar, the bottom bar and any open menu are kept as ready-made pictures at the screen's scale, so a video frame only blends them instead of redrawing every glow ring, slider and button. Only those small layers are kept this way (3.20.2 also cached a window-sized one, which made all video choppy). They're hidden for real when the controls fade out.

## [3.21.1] - 2026-12-09

### Changed
- **The Arctolite keyboard is off by default.** Every keyboard action (Edges' handles, Orbit, Assist, handwriting's Keyboard button) opens the Windows touch keyboard instead, and Windows decides when it opens by itself. A PC where Arctolite had stopped Windows' keyboard from opening by itself gets that setting back. To switch ours on, use Edges › Keyboard › Use Arctolite's keyboard. When it's on, Arctolite's keyboard comes first: Windows' own closes when ours opens and stops opening by itself. Before, Windows' keyboard won and ours stayed away.
- **Only the left, top and bottom edge handles are on by default.** The right edge is switched off, once for existing settings too. Switch it back on in Edges › Handles.
- **The Volume and Brightness slider card** (from Orbit, the Assist menu, a tap or a hold) uses Arctolite's own slider, with the accent glow.

### Fixed
- **Player: all video was choppy in 3.21.0**, not only with the menu open. 3.20.2 had made the controls into cached pictures, and one of them covered the whole window, so every frame blended a full-screen picture over the video. That's gone. While a video plays, the glows still stand still, drop shadows are taken off and put back when it stops, and faded-out controls and the flash label are hidden for real instead of being drawn fully transparent.
- **Arctolite could close while changing an Orbit slice's action.** The next sheet, the save and the page rebuild all ran inside the tap that closed the previous sheet. That could make WPF end the app while it was still handling the touch. Every sheet now hands back its answer after the tap has finished, and Orbit's slice editor waits a moment before saving. Orbit also keeps its own copy of a second ring, so editing it while Orbit is open can't change it under your finger.

## [3.21.0] - 2026-12-09
Arctolite Edges: gesture handles that work over every app.

### Added
- **Volume slider and Brightness slider actions**, for any gesture on any handle (and Orbit, the Assist menu and per-app gestures). On a swipe or slide, the level follows your finger along the edge for as long as it stays down, with a live meter. On a tap or a hold, a slider card opens near your finger. It follows touch, pen, mouse and the wheel, and closes itself 3 s after the last change.

### Fixed
- **Side and bottom handles worked only some of the time.** Every handle sat 3 px in from the screen's edge, and Windows gives a touch to the window under its first point. So a swipe starting at the very edge went to the app there: the right edge's scroll bars, or a window's resize border at the bottom. The top edge mostly escaped because swipes from the top tend to start a little lower. Handles now reach the edge itself, and settings that still had the old 3 px gap move to 0 once. A gap you chose yourself is kept (Edges › the handle › Gap from the edge).
- **Covered handles.** Every second while handles are shown, over every app, Arctolite checks which window a finger would really land on along each handle and raises the handle back on top if it isn't that window. It checks again shortly after the app in front changes. The check runs off the UI thread, so a frozen app can't stall it. Before, this guard only ran over Arctolite's own windows and the taskbar.
- **Mouse pass-through.** A touch-only band lets the mouse through while the mouse is over it. It now takes touches again the moment any finger or pen touches the screen, and after 1.2 s of the pointer resting instead of 2.5 s, so a swipe that follows lands on the band and not on the app underneath.
- **Brightness from Edges reaches external monitors** that support DDC/CI, as in Arctolite Center, not only the built-in screen.

## [3.20.4] - 2026-12-09

### Fixed
- **Browser: downloads that never finished and sat at their last megabyte.**
  - **Downloading tabs stay awake.** A background tab that is still downloading no longer goes to sleep, gets unloaded or is closed as an old tab. Unloading it cut the download off from Arctolite, so it never heard the end. Every tab now counts its own downloads, not only the one in front.
  - **A watchdog.** Every second while anything downloads, Arctolite asks the engine directly how far each download is and whether it ended, instead of relying only on its messages. A missed "finished" is caught within a second.
  - **Finishing.** When every byte is in but the engine is still finishing (Windows checks the file), the row says "Finishing: Windows is checking the file" and has a Details button that opens the engine's own downloads panel, where any question it's waiting on can be answered. A download that gets no bytes for 20 s says "Waiting for the site".
  - **A complete file counts as done.** If the file sits complete on disk under its final name, with no temporary .crdownload left, and nothing moves for 15 s, Arctolite calls it done. If the engine later blocks it (antivirus), that still wins.
  - **The log** notes what the engine and the disk show when a download sits for 20 s (no file names).

## [3.20.3] - 2026-12-09

### Fixed
- **After locking the PC or closing the lid, Arctolite ignored everything (touch, mouse and touchpad) while other apps worked.**
  - **Pictures rebuilt after a wake.** After a wake, an unlock or the display coming back on, every shown Arctolite window gets a fresh graphics surface and is redrawn. Some graphics drivers leave a WPF window's surface dead after a sleep or a lock, so it keeps its last picture and looks frozen. At worst a window blinks once right after unlocking.
  - **No staying "locked".** If the unlock (or display-on) notice from Windows never arrived, Arctolite could keep believing the PC was locked, and Home, glows and timers stayed paused. Now any press on an Arctolite window clears that state, and the hang watch also asks Windows directly every 2 seconds. The launcher uses the same healed state.
  - **Faster restart after a wake.** For 3 minutes after a wake or an unlock, Arctolite restarts itself if its UI thread is silent for 15 s, instead of 45 s. The hang watch notices unlocks itself, without relying on the UI thread.
- **Player: the controls are drawn live again when you pause.** In 3.20.2 the pictures of the bars, which were only meant for while a video plays, were never let go. Pausing now goes back to live drawing as intended.

## [3.20.2] - 2026-12-09

### Fixed
- **Player: smooth video with the controls or a menu on screen.** The video is redrawn every frame, and WPF redrew everything on top of it each time (the bars' glows, the seek thumb's shadow, text, buttons), plus 30 more redraws a second for the turning glows. While a video plays, the bars, floating cards and menus are now kept as ready-made pictures at the screen's own scale, and the Player's glows stand still (same look). Paused, music, Home and Compatibility rendering draw live as before.
- **After sleep, Arctolite stopped responding to touch.**
  - Edges' Sleep action put the PC to sleep from inside the tap, freezing the UI thread mid-touch for the whole sleep. It now waits for the tap to finish and goes through the power menu's path (Modern Standby aware). Home's Sleep and Hibernate no longer block the UI thread either.
  - Orbit, the gesture pad and the panel close when the PC sleeps and wakes. Orbit stops catching touches the moment it's dismissed and always closes, so it can't be left as an invisible full-screen window.
  - Power-event work that could stall after a wake is now off the UI thread: Mail reconnecting, and the status bar's network and volume reads. Edges re-places its windows after input, not ahead of it. Efficiency mode is left on wake.
  - **Safety nets.** If touch still goes deaf, Arctolite notices: the touchscreen reports three taps on its windows in a row and no window gets them. Arctolite then restarts itself. If the UI thread stops answering for 45 s while the PC is awake, Arctolite restarts itself too. The hang watch no longer counts sleep as a hang.

## [3.20.1] - 2026-12-08
### Added
- Browser: the tabs (and the bookmarks bar) slide away while you scroll down and come back when you scroll up, reach the top, point at the toolbar or switch tabs. Browser settings › Hide tabs while scrolling.
- Browser: Customize toolbar, from Browser settings, a right-click on the toolbar or the ⋯ menu. Show or hide any button and drag it before, inside or after the address bar, with Reset to default. Hidden buttons stay in the ⋯ menu, which can't be removed. New optional buttons: Home, Translate, Reader and Ask AI.
### Fixed
- Browser: no more black flash when right-clicking (with text selected) or opening More tools. Menus and sheets now open in a see-through window above the page instead of hiding it.
- Home: widget columns use all the free space beside a dock that isn't full, and only stop above the dock or the bottom search bar where those actually are.
- Arctolite AI (and buttons in Calendar, News, Reminders, Clock and Maps): with a black or very dark accent, accent-coloured text and icons switch to a readable shade, so there's no black-on-black.

## [3.20.0] - 2026-12-08
Arctolite Browser, now much closer to Chrome and Firefox.
### Added
- Tab strip under the address bar (the new default). Each tab has a favicon, title, sound/mute button, loading spinner and close button. You can pin tabs, drag to reorder, middle-click to close, and right-click or touch-and-hold for a tab menu (duplicate, pin, mute site, close others or to the right, reopen closed). Hover cards show a preview. All of Chrome's tab shortcuts work, and Ctrl+Shift+T reopens tabs with their history. Browser settings › Tab layout brings back the tabs-button grid.
- Live tab thumbnails: each tab is captured after every page load, and a thumbnail is never shown for a page the tab has left.
- Right-click menus for links, images, video and audio, selected text, text boxes and the page. They include open in a new or private tab, save, copy image, search image, translate, Ask AI, read aloud, spelling, paste as plain text, picture-in-picture, open in Player, save page, print, QR code and view source. Touch-and-hold opens the same menu.
- Downloads: a card with Open and Show in folder pops up when a download finishes, and a notification arrives when the browser isn't in front. The downloads list (Ctrl+J) has pause, resume, cancel, retry and search. New settings: where to save, ask each time, file types that always open, and opening PDFs in Arctolite Reader.
- Address bar suggestions from history, bookmarks and open tabs, with "Switch to this tab", inline completion and search shortcuts (yt, w, gh…). Search-engine suggestions are opt-in.
- Bookmarks bar (Ctrl+Shift+B), bookmark folders, a bookmark manager, and import from Chrome, Edge, Brave, Vivaldi, Opera, Firefox and HTML files, plus HTML export.
- History page (Ctrl+H) and Clear browsing data (Ctrl+Shift+Del) with time ranges.
- Site permission prompts with per-site memory. The lock button in the address bar shows connection, permissions, pop-ups, cookies and zoom. Site settings sheet.
- Zoom remembered per site, print, save page, view source, reader view (F9), hard reload, new windows (Ctrl+N), sign-in pop-up windows, and a pop-up blocker.
- Start-up choice (continue where you left off, new tab, home page or specific pages) and an offer to restore pages after a crash.
- A keyboard shortcuts help sheet (Ctrl+/).
### Changed
- Developer tools (F12, Inspect) are off by default. Turn them on in Browser settings.
- Saving passwords in the browser's own store is off by default; Bitwarden or iCloud Passwords are recommended. Passwords already saved still fill in.

## [3.19.1] - 2026-12-08
### Added
- Mail: in the OLED black and Dark themes, email bodies get a black or dark background with readable text, links and borders. Images are left alone. Mail settings › Dark email backgrounds (Automatic / Always original) and a per-message "Original colours" button.
- Mail: the open mailbox (Inbox, Sent, Spam, Drafts, Archive, Trash, folders, All Inboxes) gets the accent glow, styled by the "Selected email and mailbox highlight" setting.
- Browser: one-tap AdGuard Extra and AdGuard Popup Blocker userscripts for Tampermonkey. Tampermonkey is installed first if needed, and its own Install page confirms.
### Fixed
- Charging widget said "Plugged in, not charging" while charging on PCs whose firmware reports no charge rate. It now checks several Windows sources, and if there's no rate it works out the watts from how fast the charge level rises (marked ≈).
- Home widget columns no longer overlap the dock. When they don't fit they scroll with a bouncy, iOS-style overscroll (no bounce with Reduce motion).
- Bottom edge: swiping up could resize the window underneath instead of opening Task view. Swipes are now never passed to the window below; only completed taps and holds are.

## [3.19.0] - 2026-12-08
### Added
- Efficiency mode in the background (Settings › Performance, on). When no Arctolite window is visible and nothing is playing, recording, downloading, syncing or answering, Arctolite runs in Windows' efficiency mode at lower priority. It wakes instantly when you open anything, touch an edge, a notification arrives, a hotkey is used, or an alarm or timer is about to ring.
- Mail push (IMAP IDLE): new mail arrives as soon as the server gets it, with no 5-minute checks. It reconnects after sleep or network changes, and each account has a "Push (instant)" switch. Servers without push are still checked every 5 minutes.
- AI on the graphics chip: on Intel Iris Xe/Arc, AMD and NVIDIA, Automatic measures the graphics chip against the processor once and uses the chip when it's at least 1.2× faster (Settings › AI › Processor). The test never runs on battery and stops the moment you ask something.
- Faster AI answers: the fixed instructions are processed once and reused, and the processed instructions are saved, so they're restored instantly after the model reloads.
- Browser: extensions work in private tabs (per-extension "Allow in private tabs"). Bitwarden and iCloud Passwords are one-tap installs. Bitwarden's panel opens at full size with Fill for the current site and Ctrl+Shift+L. iCloud Passwords gets an experimental bridge to the iCloud for Windows app (Settings › "Let extensions talk to Windows apps"), plus a toolbar button that opens iCloud Passwords for the current site.
- Charging widget: watts going into the battery (or an estimate of the charger's total input where the PC reports whole-system power), time until full, time left on battery, charge level and a 15-minute graph.
### Changed
- Music, Podcasts, Voice Memos and Player release the audio device after a few seconds paused and resume exactly where they were. Position timers run only while playing.
- VLC's high-resolution timer request is held only while playing.

## [3.18.0] - 2026-12-08
Battery, memory and responsiveness release. Nothing looks different.
### Changed
- Start-up: Home appears first. App scanning, the update check, AI and Messages set-up, the Edges extras and widget downloads follow a few seconds later at low priority, or immediately when you open what needs them. The weather widget shows its last report right away.
- Background work (app and icon scanning, search indexing, feed parsing, clean-ups, podcast file writes, the idle AI engine) runs in Windows' efficiency mode at low priority.
- Periodic timers share wake-ups. On battery, background refreshes run less often, and News, Weather and Podcasts download only what has changed. Weather alerts, Mail and on-screen clocks are never slowed.
- Window and process tracking uses Windows events instead of repeated scans.
- The AI model is released from memory after 5 idle minutes (Settings › AI › "Free memory when the AI is idle") and starts reloading as soon as you open the island or start typing. Speech models are released after 3 idle minutes. Hidden web views use less memory and are suspended after 30 s.
- Home icons are decoded at the size they're shown and cached on disk. Memory is returned to Windows after Arctolite has been in the background and idle.
- Weaker PCs (low graphics tier, under 8 GB of memory or 4 or fewer cores) get extra savings that don't change the look. Override in Settings › Advanced › Device class.
### Added
- Podcasts › "Only when plugged in" for automatic downloads (on).

## [3.17.0] - 2026-12-08
Performance release: the same look as 3.16.3, with less work.
### Changed
- See-through windows (AI island, banners, Notification Center, Orbit, Assist, the edge panel, Quick Ask and more) are drawn with Windows' graphics-card transparency. Frames are no longer copied back to the processor every time they change.
- Accent glows each animate on their own, still all in step, instead of through one shared 30 fps timer. Glows that stand still need no timer at all.
- Glows, the home clock and widgets, wallpapers, Weather skies, Reader and Photos animations, AI chat effects, the intro and tutorial and more pause while nobody can see them: minimised, hidden, covered, on another desktop, display off or PC locked. They catch up instantly when seen again.
- Arctolite Center updates from Windows change notifications (volume, output device, mixer, Wi-Fi, radios, battery, brightness, media) instead of timers, and does nothing while closed. It opens with the last known values right away. Brightness and the Bluetooth count now also update while it's open.
- The Center volume slider no longer calls the audio system on the UI thread.
### Added
- Settings › Accent glow › "Pause glow animation in battery saver" (on): glows stay visible but still while Windows' battery or energy saver is on.
- Settings › Advanced › "Compatibility rendering" (off): draws and animates everything the 3.16.3 way, if anything looks or behaves wrong on your PC.

## [3.16.3] - 2026-12-08
### Fixed
- The AI engine failing to start on PCs without the Microsoft Visual C++ Runtime was wrongly reported as "blocked by Windows or your antivirus". Arctolite now checks which DLLs the engine needs and names any that are missing.
### Added
- When the Visual C++ Runtime is missing, the AI island, the AI window and the intro offer "Install it". Arctolite downloads it from Microsoft, checks the Microsoft signature, installs it after a Windows permission prompt and starts the AI again.

## [3.16.2] - 2026-12-08
### Added
- Radial menu: the selected item gets the accent glow, and labels have a strong dark shadow so they stay readable on light backgrounds.
- Mail: the selected email gets the accent glow. Mail settings › Selected email highlight offers Glow, Accent, White or None, with an Accent or custom colour.
### Changed
- Mail uses modern scrollbars that match the Mail window's look, including OLED black and the message body.
- Mail setup no longer asks for your name. An optional display name is in the account's settings, and without one mail is sent from the address alone.
### Fixed
- The bottom edge (Arctolite Task view) now works. It sits at the real bottom of the screen over the taskbar instead of above it, where the taskbar took every swipe. Taps and press-and-hold on the band are handed on to the taskbar.
- The AI island no longer asks to download Gemma 3 1B again after setup. Setup now also downloads the AI engine (llama.cpp), and the island offers only what's actually missing.
- No more "application was unable to start correctly (0xc0000022)" box. Engine files Windows refuses to run are found before start and unpacked again, and a missing Visual C++ runtime is explained with a download link.
- The installer's "Launch Arctolite" now starts Arctolite as you, not elevated.

## [3.16.1] - 2026-12-08
### Fixed
- Accent glow animations no longer run slowly on the setup screens. The setup card's shadow no longer redraws the whole screen every frame, and animations keep real-time speed even when frames arrive late.
- AI model downloads no longer report "the download didn't finish" when the AI engine can't start. The downloads are kept, and the engine start is retried with backoff and unpacked again once. If Windows or antivirus blocks the engine (for example exit code 0xC0000022), a clear message names the folder to allow and offers "Try again". Leftover engine processes from a crashed Arctolite are cleaned up, and only Arctolite's own ones are touched.
- Edge handles now work over the Arctolite home screen. Fake mouse moves from the home screen no longer make the touch-only handles let input through, and the handles are raised only when something actually covers them.
- Edge look settings (opacity, size, colour) apply live while you change them.
### Added
- Edges › Interaction opacity (15% by default): a handle briefly shows at this opacity while you touch it, then fades back.

## [3.16.0] - 2026-12-08
### Edges
- Handles work everywhere, including over the Arctolite home and Arctolite's full-screen apps.
- Both side handles are full length, 8.5 px wide with a 27 px touch area and 0% opacity by default. Opacity can now go down to 0%.
- Right handle: swipe in opens Arctolite, swipe in and hold opens Start, a long swipe opens Arctolite Task view, sliding along changes the volume from 0 to 100% in one stroke, and touch and hold opens the radial menu.
- Left handle: tap opens the AI island, sliding along changes brightness from 0 to 100% in one stroke, and touch and hold opens the radial menu. Double tap and two-finger swipes on both side handles do nothing.
- New invisible touch edges everywhere: swipe down from the top for Center, swipe up from the bottom for Arctolite Task view. The mouse passes through them.
- New actions: Task Manager, Arctolite Task view and Ctrl+Alt+Delete. Ctrl+Alt+Delete opens Windows' screen when policy allows; otherwise Arctolite shows Lock, Switch user, Sign out, Change password and Task Manager.
- Radial menu: Task Manager, Task view and Ctrl+Alt+Delete replace Screenshot, Play/Pause and Center.
- Drawn gestures are off by default, and turning Gestures off also turns off drawing from the handles.
### Keyboard
- The on-screen keyboard opens only when you tap a text field with touch or pen, and closes by itself when it opened by itself and the field loses focus or is completed.
### Home and default apps
- Newly installed programs are added to Home (on by default, with a switch in Settings and the intro).
- Default apps lists every file type each app opens, each with its status and a "Make default..." button. File types that no other app handles are set to Arctolite automatically, and a guided "Set all defaults" step covers the rest.

## [3.15.2] - 2026-12-08

### 🐛 Fixed
- **Messages:** the white box after each message (Phone Link's info icon, an icon-font character) no longer appears in bubbles or conversation previews; emoji are kept

## [3.15.1] - 2026-12-08

### 🐛 Fixed
- **Settings search** finds the accent glow, accent colour and animation controls ("dock glow" → Glow on the dock) and option names in choice rows; glow/halo/shine are synonyms
- **Search text with a black accent:** matched words and selections use a readable colour instead of the raw accent
- **Messages (iPhone):** bubbles show just the message — Phone Link's "Message from …, date, initials, name" label text is stripped (times inside a message are kept); the timestamp and sender come from it instead
- **Messages setup:** Open Phone Link and the other step buttons are accent buttons with the glow

## [3.15.0] - 2026-12-08

Built and tested on a Mac (3,316 automated tests); 3.15.0 hasn't run on Windows yet.

### 👉 What to try first
1. Select an app on Home with the keyboard or a tap: the AI-island glow (Settings › Appearance › Selected app highlight)
2. The new minimise button left of the X
3. Turn on widget glow: no longer cut off at the edges or top
4. Calculator's orange keys; Translate opens Detect → English
5. Maps in Dark/OLED looks

### ✨ New and changed
- **Selected app highlight** is the island glow on Home, folders, dock and App Library (choose Glow, White outline, Accent outline or None)
- **Minimise button** next to the X on the launcher
- **Glow on the dock** (optional); widget glow no longer clipped at screen edges or under the top bar
- **More glow:** Files selection (switchable), Browser loading bar, Music and Player seek/volume, Podcasts seek and new volume slider, Reader progress, Reminders quick-add box, Voice Memos record button, Whiteboard New board
- **Control Center:** the redundant "Ask AI — type or speak" tile is removed (use the AI island tile)
- **Calculator:** orange operator keys by default; Button colour: Orange, Accent or custom
- **Translate:** Detect → English by default
- **Messages:** received bubbles iPhone blue, yours grey by default; both colours customisable with a live preview
- **Maps:** dark OpenStreetMap style and a dark approximation of Google's map in Dark/OLED looks (not on satellite or Street View)
- **Readability with a black accent:** Music's Open Songs button and Browser's dark-mode button

## [3.14.0] - 2026-12-07

Built and tested on a Mac (3,261 automated tests); 3.14.0 hasn't run on Windows yet.

### 👉 What to try first
1. Settings › General › Interactive tutorial: watch each step demonstrate itself, then everything goes back as it was
2. Look at any slider or switch: the glow is now the AI island's own (no white)
3. Settings: type "ai" in the new search box
4. Replay the intro: the Looks page asks about iOS-style icons

### ✨ New and changed
- **Interactive tutorial is a guided demo:** an animated finger swipes to the App Library, makes a folder, opens an app's menu and Change icon, customises a widget (clock face, note colour), opens the widget gallery, Control Center and notifications, types a search, shows an edge swipe, the AI island and Settings; touching anything stops it ("Replay this step"); your settings, layout, widgets and icons are snapshotted and restored at the end — even after a crash
- **Accent glow is identical to the AI island's** (colours, brightness, speed, pulse); "Include accent colour" is now off by default and never lightens to white; no white outline on black controls while the glow is on
- **Window bar:** the current window's glow is no longer covered by the Start button or cut off at the ends
- **Settings search:** finds settings by name, description and related words ("ai", "wifi", "dark"…), jumps to the row and highlights it
- **Intro Looks page:** choose Arctolite icons or iOS-style icons, with previews
- **Notification panel:** "Notifications" on solid black, on its own line so it's never cut off

## [3.13.0] - 2026-12-07

Built and tested on a Mac (3,221 automated tests); 3.13.0 hasn't run on Windows yet.

### 👉 What to try first
1. Look at any slider or switch: the accent glow now matches the AI island's (Settings › Appearance › Accent glow for time, widgets and the window bar)
2. Ctrl+Alt+I › New: it starts listening; the globe turns web search on (off by default)
3. Type in Notes and close it: saved automatically
4. "Take a quick tour of what's new?" — or Settings › General › Interactive tutorial

### ✨ New and changed
- **Accent glow** is drawn exactly like the AI island's glow (it was dimmer: no crisp edge band and faint rings), includes your accent colour by default (a light rim keeps black controls visible on dark looks), glows around sliders, and can glow on the time, widgets (all or per widget) and the active window in the window bar
- **AI island:** the settings gear no longer gets cut off; a globe button turns web search on or off (off by default for fast, offline answers); New starts listening
- **Notes save automatically** (about a second after typing, on tab switch, focus loss, close and sign-out); untitled notes are named from their first line; never overwrites a file changed elsewhere
- **Notification panel:** "Notifications" and app names sit on a dark pill
- **App Library** has its own grid-shaped page indicator
- **Center's top-edge handle** hides as soon as Center opens
- **Interactive tutorial** is offered once to existing users and its replay from Settings is reliable

## [3.12.0] - 2026-12-07

Built and tested on a Mac (3,193 automated tests); 3.12.0 hasn't run on Windows yet.

### 👉 What to try first
1. Set a 1-minute timer in Clock, then close Clock: it rings anyway (Timers › Test sound)
2. Messages: new texts appear within a second or two
3. Settings › Control Center: colours for the panel, tiles and animated sliders
4. Right-click the clock on Home to customise it
5. Settings › General › Interactive tutorial
6. Settings › Backup › Export my data: everyday formats

### ✨ New and changed
- **Interactive tutorial** after setup (and in Settings): spotlights the real Home and waits for you to swipe pages, reach the App Library, make and open a folder, change an icon, customise and add widgets, open Control Center from the Wi-Fi/Bluetooth/battery area, search, edges, the AI island and Settings
- **Intro** pages turn only with left/right swipes, sideways drags and Left/Right keys; up/down scrolls
- **Messages:** real-time updates from Phone Link's window (UI Automation events plus fast polling), and new-message notifications from a gentle background check even with Messages closed
- **Control Center:** Settings › Control Center colours (panel, frost, tiles, icons, text, slider fills as colour / gradient / animated, presets One UI, iOS, OLED, Neon, Pastel); the "Notifications" heading has a strong shadow; Live Activities stay in the notification panel only (no pill or Home strip); the top-bar Center button is gone (tap Wi-Fi/Bluetooth/battery)
- **Home clock:** right-click or hold to choose font, weight, size, colour (incl. animated), 12/24 h, seconds, date format and position, or hide time/date
- **Export my data** uses everyday formats: .txt notes, .png/.pdf whiteboards, edited photos as .jpg, places as .kml/.csv; Markdown and Arctolite's own files are optional

### 🐛 Fixed
- **Timers and alarms didn't ring** unless Clock was open (Windows silences alarm toasts while a full-screen app like Arctolite is in front): Clock now runs in the background while Arctolite runs and rings itself, looping until Stop, without needing Windows Media Player; timers that ended during sleep ring on wake

## [3.11.0] - 2026-12-07

Built and tested on a Mac (3,105 automated tests); 3.11.0 hasn't run on Windows yet.

### 👉 What to try first
1. Start a timer in Clock: a Live Activity appears in the pill at the top and beside Control Center
2. Open Control Center: notifications line up beside it until you dismiss them
3. Settings › Notifications: per-app switches, Do not disturb, banners everywhere
4. Settings › Appearance: the new default black accent
5. The Calendar icon shows today's real weekday and date
6. Dictation › Accurate (Parakeet) now downloads

### ✨ New and changed
- **Notifications for every app** through one hub: calendar, reminders, alarms and timers, new mail, Phone Link texts, news digest, new podcast episodes, weather alerts, AI answers, transcripts, finished downloads and file jobs, screen recordings, sky events; per-app switches, Do not disturb, history
- **iOS-style banners** at the top over Arctolite (or everywhere), stacked, swipe to dismiss, tap to open
- **Notification Center** beside Arctolite Center (left or right) — stays until dismissed
- **Live Activities:** timers and stopwatch, recordings, downloads, casting, now playing and AI answers as live cards, a pill at the top of the screen and a strip on Home
- **Windows notifications in Arctolite** (opt-in): needs Arctolite registered with a package identity; guide in docs/NOTIFICATIONS.md. Phone Link texts already show via Messages
- **Default accent is black** (#000000); it now renders truly black (the glass sheen made it grey), with a thin outline on dark looks and readable light text wherever the accent was used for text
- **Intro welcome page:** choose Match Windows, Light, Dark or OLED black
- **AI model lists** show Gemma 3 1B (and what you have) with "Show all models"
- **Calendar icon** shows today's weekday and date, updating at midnight
- **Icons:** AI → Image Playground; Assist → an iOS-style Settings gear

### 🐛 Fixed
- **Accurate speech (Parakeet) couldn't download:** its archive's ./-prefixed paths were skipped when unpacking; broken archives are deleted so Retry works; errors name the failing address
- Alarms and timers always ring, even if Clock's notifications are switched off

## [3.10.0] - 2026-12-07

Built and tested on a Mac (3,041 automated tests); 3.10.0 hasn't run on Windows yet.

### 👉 What to try first
1. Start the intro (Settings › General › Show the intro again), minimise it, open another app, come back — it's where you left it
2. Open Arctolite Center: compact tiles, no scrolling
3. Settings › Appearance › **Accent glow**
4. Dictate something: the new **Accurate** speech recognition (Parakeet)
5. With no AI model installed, open the AI island: Download Gemma 3 1B right there
6. Add a widget with + and customise it before adding
7. Right-click an Arctolite app › Change icon › Use the iOS icon

### ✨ New and changed
- **Intro and setup** behave like a normal window: switch to other apps (e.g. a firewall) and back, minimise without losing your place, downloads keep going, and a closed Arctolite resumes the intro at the same page; blocked downloads say "check your firewall" with Retry
- **Arctolite Center** never scrolls: compact one-row Wi-Fi/Bluetooth/other tiles and thin sliders; it widens and adds columns before shrinking anything
- **Accent glow:** the AI island's animated multicolour glow around accent buttons, chips, tabs and switches (on by default; colourways Island, Gemini, Aurora, Sunset, Ocean, Neon, Accent only, Custom; strength and speed; also on the intro's Looks page)
- **Speech recognition:** new offline **Accurate** engine (NVIDIA Parakeet 110M via sherpa-onnx, ~6% word errors vs ~31% for the old Vosk engine, live text as you speak, works on ARM64 too) for AI, the island, Center, Edges dictation, Translate (English) and Voice Memos; Parakeet 0.6B and Whisper small.en as options; Fast (Vosk) and Windows still available
- **AI island:** "Download Gemma 3 1B" right in the card (terms, progress, then your question is answered)
- **Home:** App Library is the last page; widgets are customised before adding (live preview in the gallery); Bluetooth batteries can hide device names
- **Icons:** each Arctolite app's Change icon sheet offers "Use the iOS icon" and "Change all icons to iOS"; Voice Memos gets Apple's real icon (AppIcons.co), AI → ChatGPT, Bible → YouVersion

## [3.9.0] - 2026-12-07

Built and tested on a Mac (2,950 automated tests); 3.8.0 hasn't been confirmed on Windows yet, and neither has 3.9.0.

### 👉 What to try first
1. Home with no right-side widgets: the icons are centred with extra columns filling the space
2. The **+** button: Add a widget (gallery with previews) or Add an app
3. Customise a clock widget: 11 faces, including OLED black, Neon and Railway
4. Customise the Bluetooth batteries widget: names, icons, colours, ring or bar
5. Settings › Icons › **Use iOS-style icons for Arctolite apps**
6. Swipe to the App Library (page 2): one page of smart folders from your Start menu, desktop and taskbar
7. Settings › Backup › **Export my data**

### ✨ New and changed
- **Home grid:** columns are automatic (unless you set a count), so with no right-side widgets the icons fill the width and sit centred with equal gaps
- **App Library:** one page of 11 smart folders built from the Start menu, desktop shortcuts, taskbar pins and installed programs, without duplicates; "Show App Library page" setting
- **Widgets:** 11 analog clock faces (7 dark, including OLED black) with second-hand options; the **+** button opens a widget gallery as well as Add an app; Bluetooth batteries: per-device names and icons, level colour (automatic, accent, green, any colour), ring / bar / column / percentage, large or compact
- **Arctolite Center** scales to the screen and scrolls if needed; labels shrink or wrap instead of being cut off
- **AI island** reads with **Heart (HD)** by default, offering it once if it isn't downloaded
- **iOS-style icons for every Arctolite app** with one switch (icons are the app makers' artwork from iOS Icon Gallery, for personal use)
- **Export my data** (notes, voice memos, whiteboards, highlights, calendar, reminders, places, feeds, bookmarks…) to a zip, offered before uninstalling or resetting and in Settings › Backup

### 🐛 Fixed
- Two Bluetooth devices with the same name crashed the batteries widget

## [3.8.0] - 2026-12-07

Built and tested on a Mac (2,810 automated tests); 3.7.0 was confirmed working on Windows, 3.8.0 hasn't run there yet.

### 👉 What to try first
1. Replay the intro (Settings › General): widgets with switches, the AI page's model chooser (Gemma 3 1B preselected), Default apps, and Choose apps as the last page
2. Home: date, weather and now playing down the left; the search bar from the Center button to Wi-Fi; App Library on page 2
3. Reader › a comic: Guided view is on, with the camera gliding panel to panel
4. Settings › Icons › iOS look
5. Try the portable zip from a USB drive

### ✨ Changed
- **Animations everywhere follow only Arctolite's own Reduce motion** — Windows' "Animation effects" setting no longer silently freezes Arctolite's animations (it had frozen Weather, the accent and the comic camera)
- **Intro:** Choose apps on Home is the last page; widgets page with switches (date, weather, now playing on; notes and the rest addable) and spacing; AI page with a full model chooser (Gemma 3 1B preselected on every PC, download prompt), Heart HD voice ticked, the island's speech model downloading automatically; new Default apps page
- **Home:** left column date → weather → now playing, notes off by default; search bar spans from the Center button to Wi-Fi when there are no right-side widgets; tighter widget spacing (and a "Space between widgets and apps" slider); the icon grid reflows at once when widgets change; with "only apps I add" the dock isn't filled with discovered apps (earlier auto-added ones cleared once); App Library is page 2
- **Comics:** Guided view on by default with a labelled pill and first-time hint; panel detection handles coloured/black gutters, full-bleed art and noisy scans, and pages without clear panels are shown in parts so the camera always moves; status line in Aa
- **Messages:** received bubbles use the accent colour (Bubble colours… setting)
- **AI island** reads answers aloud (speaker button, setting)
- **About** shows the real version, build date, architecture and install type
- **Icons:** swap app icons from iOS Icon Gallery and AppIcons.co (per app or an "iOS look" pass; icons are the app makers' artwork, downloaded only when you pick one, for personal use)
- **Portable:** Arctolite-Portable-x64.zip / -ARM64.zip keep everything beside the exe and change nothing in Windows
- **Source:** AGENTS.md, CLAUDE.md and docs/ARCHITECTURE.md explain the code for people and AI assistants

## [3.7.0] - 2026-12-07

Built and tested on a Mac (2,704 automated tests); 3.6.0 was confirmed working on Windows, 3.7.0 hasn't run there yet.

### 👉 What to try first
1. Messages: open a conversation — Phone Link stays in the background; sent bubbles are iMessage blue / SMS green
2. Ctrl+Alt+I: the AI island starts listening right away and stays a small card
3. Settings › Default apps: make Arctolite your browser, PDF reader, photo viewer and more
4. Intro (Settings › General › Show the intro again) › Arctolite AI page: download the AI model and a voice with samples
5. Voice picker › Natural HD voices (Kokoro): 20 American and 8 British voices
6. Browser: the moon button darkens the page you're on at once
7. Reader comics › Guided view: cinematic camera (Aa › Camera)

### ✨ New and changed
- **Messages:** opening a thread no longer brings Phone Link to the front; iOS-style bubbles (iMessage blue, SMS green, grey received; setting to use the accent instead)
- **AI island:** listens as soon as it opens (toggle on the card), downloads speech in place or uses Windows speech, never opens the AI app unless you tap Open in AI
- **Switches:** Settings › Privacy › Microphone (off keeps every app away from the mic) and Settings › General › AI (off hides every AI feature and stops the model; also on the intro's new Arctolite AI page)
- **Voices:** Joe then Lessac recommended; a first-use prompt offers a natural voice with a sample; new **Natural HD voices (Kokoro)** via sherpa-onnx (one 350 MB download)
- **Intro:** new Arctolite AI page (use AI, recommended model for this PC, voices with samples)
- **Default apps:** Arctolite registers with Windows for web links, PDF, EPUB, comics, images, video, music, text, calendar and mail files; Settings › Default apps shows what's default and opens Windows' page
- **Home:** with "only apps I add", new apps go to the App Library, never Home
- **Uninstall / Reset everything:** removing settings and data now really removes everything (after all windows close), including old LaunchGlass data; Settings › Advanced › Reset everything
- **Arctolite Center** handle stays available over the launcher home
- **File picker:** sort by Name, Date modified, Type or Size
- **Browser:** dark pages apply to the current page and all tabs immediately
- **Comics Guided view:** cinematic camera glides, dolly between distant panels, slow drift on big panels, camera speed setting

## [3.6.0] - 2026-12-06

Built and tested on a Mac (2,643 automated tests); 3.5.0 hasn't been confirmed on Windows yet, and neither has 3.6.0.

### 👉 What to try first
1. A-Weather: the sky now moves and fills the whole window (rain, snow, lightning, fog, stars)
2. Press **Ctrl+Alt+I** (or Center's AI island tile): ask by voice or typing while your other apps stay visible
3. Center › **Share**: put copied text on your own rentry.co address and open it on another computer
4. Reader: open a comic, pinch to zoom, then press **G** for Guided view (panel by panel)
5. Reader › Add books: the picker is now Arctolite Files (Settings › General › Files to switch back)
6. Bible: Text settings › Columns
7. Messages with an iPhone: if it still shows nothing, send Messages › ⋯ › Diagnostics (now with a privacy-safe map of Phone Link's window)

### ✨ New and changed
- **A-Weather:** the animated sky was frozen on battery and with Windows' animation effects off; now only Weather's Moving sky and Arctolite's own animation settings stop it (battery saver lowers it to 30 fps). Full-window immersive sky with depth rain and splashes on the cards, snow, lightning lighting the clouds, drifting fog, god rays, twinkling stars, Moon and shooting stars, parallax scrolling and a crossfade between places
- **AI island:** a dynamic-island pill at the top of the screen with a Siri-like glow, voice or typed questions, a small answer card and follow-ups, without taking over your screen (Ctrl+Alt+I, Center tile, Edges/Assist action)
- **Center › Share:** shares text to a fixed rentry.co address (updated in place each time) with a QR code; paste.to, fluffle.cc and yaso.su don't allow apps to post
- **Arctolite Files as the file picker** in every Arctolite app (setting to use Windows' dialogs instead)
- **Reader comics:** pinch / Ctrl+wheel / double-tap zoom and pan, Fit screen / width / height / actual size, and **Guided view** that glides panel by panel
- **Bible:** column view (Auto / 1 / 2 / 3)
- **One Ask AI button** with a question field, Ask and Summarise; **Send to** buttons are compact
- **Player:** no play button over a paused video
- **Photos:** zoom where you double-tap, pinch or Ctrl+wheel, flick to pan
- **Browser:** dark pages off by default with a moon toolbar button; a real Dark Reader extension is recognised (no prompt to add it again, its settings one tap away)
- **Messages:** encrypted Phone Link databases are detected and skipped; the window reader finds conversations at any depth and loads unrendered items; diagnostics include a privacy-safe outline of Phone Link's window

## [3.5.0] - 2026-12-06

Built and tested on a Mac (2,556 automated tests); 3.4.0 was confirmed working on Windows, 3.5.0 hasn't run there yet.

### 👉 What to try first
1. Type in the Home search bar: notes, mail, messages, files, events and AI chats appear grouped by app; try "12 mi in km" or "time in Tokyo"
2. Open Arctolite Center › pencil: add the Wi-Fi, Bluetooth, Sound output, Now playing, AI and Volume mixer tiles
3. Files: press Space on a file; open a .zip or .7z like a folder; Storage › sunburst
4. Player: the new Home page (Continue watching, Movies, Shows), Tools (screenshot, A-B, frames) and Cast
5. Photos: Edit (crop, straighten, light, colour); Notes: History, Export, Templates, Lock
6. Reader: select text to highlight; open a CBZ comic or a MOBI book; Aa › Page turn, Auto-scroll, Brightness
7. Whiteboard: New board › a template; draw a rough circle and hold; select ink › To text
8. Maps: OpenStreetMap mode › download the area on screen; Nearby; Translate: Camera, Screen and Documents
9. AI: attach a PDF or photo; Run a Python block; "remind me to call Sam at 5"; Ask AI and Send to in every app

### ✨ New
- **Universal search** across Notes, Mail, Messages, Files (Windows Search index), Calendar, Reminders, AI chats and the Bible, with instant answers (maths, units, currency, dates, time zones); a switch per source in Settings › Search
- **App Library:** Categories / A–Z / Most used / Recently added, and All / Arctolite / Windows apps
- **Arctolite Center:** editable tiles (Wi-Fi networks, Bluetooth devices, sound output, now playing for any app, AI with microphone and chat), a per-app **volume mixer**
- **Edges per-app actions:** swipes do the right thing in each app (Reader pages, Player/Music/Podcasts seek and skip, Photos next/previous, Browser back/forward), customisable for any app
- **Files:** tab menu, pattern batch rename with date tokens, Quick Look (Space), browse and extract zip/7z/rar/tar and compress to zip, sunburst storage map, tag filter and smart folders, cloud folders with sync status and "Always keep on this device" / "Free up space"
- **Player:** Home with Continue watching and a Movies/Shows library with watched marks, next episode, screenshots, A-B repeat, frame steps, 0.25–4× with pitch kept, per-video subtitle delay and outline, web subtitle search, Chromecast and DLNA casting
- **Photos:** non-destructive editing (crop, rotate, flip, straighten, light, colour) with Save as copy or Save (original kept)
- **Notes:** version history, export to PDF / Word / Markdown, templates, locked notes (PIN, Windows Hello)
- **Calculator:** searchable history tape; **Podcasts:** bookmarks with notes
- **Reader:** highlights and notes (exported to Notes), comics (CBZ/CBR/CB7/CBT), FB2, MOBI/AZW3, curl or slide page turns, auto-scroll, brightness and warmth, optional progress sync through a folder (OneDrive)
- **Voice Memos:** optional automatic transcription, searchable, tap a word to play from there, approximate speaker labels
- **Whiteboard:** infinite canvas with minimap, layers, better shape snapping, handwriting to text, templates (planner, Kanban, mind map, flowchart), shapes and connectors, pictures, PDF pages and web cards, export to PDF or PNG
- **Maps:** OpenStreetMap mode with downloadable offline areas (OpenFreeMap), saved place lists with notes and photos (GeoJSON, Google Takeout import), Nearby with "open now"
- **Translate:** live camera translation, translate a screen region, translate PDF and Word documents keeping the layout
- **AI:** reads code files and (without a vision model) pictures via OCR; Explain / Fix / Run on code blocks (Python sandbox, always asks); does things in Arctolite apps after confirming; **Send to** and **Ask AI** in every app (Ask AI can be switched off)

## [3.4.0] - 2026-12-06

Built and tested on a Mac (2,085 automated tests); 3.3.0 was confirmed working on Windows, 3.4.0 hasn't run there yet.

### 👉 What to try first
1. Settings › Appearance › Accent animation: pick one — the accent now moves everywhere (the line under it says "running", or why it's paused)
2. A-Reader: pinch, Ctrl+wheel or A−/A+ — the text itself resizes, even in books with fixed font sizes
3. Home: press and hold an app, drag it onto another app and hold a moment to make a folder
4. Page 1: every Arctolite app, A–Z, named plainly (Files, AI, Browser…)

### ✨ Changed
- **Home:** Arctolite's own folders are gone; Arctolite apps sit A–Z at the start of page 1 (one-time move; your own folders and apps are left as they are). Labels drop the "A-" prefix (search still finds "A-Files" and "Arctolite Files"; where a Windows app has the same name, search and the App Library mark Arctolite's)
- **Folders by dragging:** hold an app, drag it onto another and hold ~0.4 s (a ring shows the folder forming); drop on a folder to add to it

### 🐛 Fixed
- **Accent animation only moved in the previews:** it paused itself when Windows' "Animation effects" or energy saver were on; a chosen animation now runs (pausing for Arctolite's own Reduce motion, battery saver on battery, or when nothing is on screen), and a status line says which. More elements follow the live accent (snap zones, AI chat, Bible read-aloud, Podcasts chapters)
- **A-Reader text size didn't change the text** in books that set fixed sizes (px/pt, keywords, inline styles): every size in the book now scales, keeping your place; changing settings while a chapter loads no longer loses the place

## [3.3.0] - 2026-12-05

Built and tested on a Mac (2,049 automated tests); 3.2.0 was confirmed working on Windows, 3.3.0 hasn't run there yet.

### 👉 What to try first
1. Settings › Appearance › **Accent animation**: pick Rainbow, Wave, Pulse, Aurora, Gemini… and a palette (or build your own) — the accent moves across Arctolite
2. Hover over Home icons: the new soft accent **Glow** (Solid, or Animated)
3. A-Weather: the live sky — clouds, rain, snow, lightning, stars and the odd shooting star
4. A-Almanac: the photographic Moon
5. A-Reader: pinch or Ctrl+wheel to change text size; Aa › Columns for two pages side by side in landscape
6. A-News: pinch to change card size
7. A-Calculator › Convert in landscape

### ✨ New and changed
- **Accent animation:** Solid (default), Rainbow, Wave, Pulse, Breathe, Aurora, Shimmer, Heartbeat, Candle, Gemini, Sunset, Ocean; palettes (My accent, Gemini, Aurora, Sunset, Ocean, Neon, Forest, Candy, Fire, Ice, Pastel, Custom 2–5 colours) and speed. Pauses when nothing's on screen, with battery saver, or with animations off
- **Accent previews animate** (they were held still whenever the PC was on battery)
- **Glass tint** defaults to 15%; **icons under the mouse** default to a round accent **Glow** (Solid or Animated)
- **Accent everywhere:** Calculator, Clock, Translate, widgets and shared buttons follow the accent live
- **A-Bible:** words of Jesus stay red across italic supplied words (e.g. "some", "it" in John 2:8; imported Bibles are repaired once); the "imported from…" line under chapters is gone
- **A-Reader:** text size by pinch, Ctrl+wheel or buttons; EPUB columns Auto / 1 / 2 / 3
- **A-News:** card sizes from a compact list to extra large, by pinch, Ctrl+wheel or the toolbar
- **A-Calculator:** the converter fills landscape; category names are never cut off
- **A-Almanac:** a photographic Moon from NASA's lunar maps, lit for the real phase, with earthshine
- **A-Weather:** an animated sky for the current conditions (time of day, clouds, rain, drizzle, snow, sleet, hail, fog, thunder, sun, stars, Moon, shooting stars)
- **A-AI:** chat-only and limited models are hidden by default, like large ones

### 🐛 Fixed
- The accent colour could stop changing in every app after the Bible's text selection had been used (it froze the shared accent)

## [3.2.0] - 2026-12-05

Built and tested on a Mac (1,973 automated tests); 3.1.0 was confirmed working on Windows, 3.2.0 hasn't run there yet.

### 👉 What to try first
1. Open an Arctolite app from Home, then close it: the launcher is simply there — it never minimized
2. Replay the intro (Settings › General) and change the search bar, window bar, widget size or accent: the picture on each page follows
3. Settings › Appearance: **Any colour…** for the new colour picker (hex and RGB), and the wallpaper **Blur** slider
4. A-Weather: tap a day for its forecast paragraph and hour-by-hour chart; alerts appear as a banner (US and Canada)
5. A-Bible: your imported EPUB no longer shows doubled verse numbers, and read-aloud skips them
6. A-AI: the model picker's green, yellow and red tags, and a notification when a long answer finishes

### ✨ New and changed
- **Intro and setup:** live previews on every settings page (Home screen, widgets, edges, Assist & Orbit, Center, looks); "Choose apps on Home" opens the picker over the page instead of jumping to the last page
- **Accent colour:** a full colour picker (colour square, hue, RGB, hex, recent colours); accent buttons show animated gradients
- **Wallpaper blur slider** (0 = sharp) in Settings, the intro and setup
- **Arctolite's own handle** can no longer sit at the top (that's Arctolite Center's place); a saved Top moves to a free side
- **No Arctolite tile:** Arctolite's own exe and shortcuts are no longer listed as an app
- **Folder highlight** uses the accent colour
- **Launcher and apps:** opening an Arctolite app no longer minimizes the launcher; it waits behind the app and is there instantly when you close it
- **A-Weather:** severe weather alerts (US National Weather Service, Environment Canada) with banner, details and notifications; 48-hour hourly strip with wind; tap a day for a written forecast, chart and stats
- **Voices:** Joe is first and the default English voice; a natural voice downloaded in any app is used by every app that hasn't chosen its own
- **A-AI:** notification (or sound) when an answer finishes; every model has a green / yellow / red fitness tag for this PC with the reason
- **A-Bible:** EPUB import removes duplicated verse numbers (already imported Bibles are cleaned once automatically); read-aloud never speaks verse numbers or note markers
- **Icons:** realistic, skeuomorphic objects on transparent backgrounds (no tiles)

## [3.1.0] - 2026-12-05

**A setup you do in the intro, one look for every app, and apps that work offline.** The intro's pages now carry their own live settings, one look choice applies to Arctolite and every app, Arctolite AI has 55 models and answers without the internet (offline Wikipedia, places, eclipses, the periodic table), Bible, Translate and AI read aloud with 63 natural voices, Calendar gets Sky & Earth layers, and the icons are flat. 3.1 was **built and tested on a Mac**. 3.0.1 has been confirmed working on Windows by a user; **3.1 hasn't been run on Windows yet**: please report anything that doesn't work as described.

### 👉 What to try first
1. **Settings › General › Show the intro again:** change things on each page (search bar, widgets, edge handles and what each one does, Assist, Center, the look) and see them apply as you touch them
2. **Looks page:** pick **Dark** or **OLED black** once and open a few apps: every Arctolite app follows, including ones you've never opened
3. **Close an app** you opened from Home: Arctolite comes straight back (*Settings › General › Show Arctolite when an app closes*)
4. **Arctolite AI › Settings › Models:** see what's **Recommended for this PC**; then **Settings › Offline features**, download the places pack and *Wikipedia: top articles* (297 MB), turn Wi-Fi off and ask "what is a crocodile?" or "when is the next solar eclipse visible in Ohio?"
5. **Bible › Reading voice…** (or Translate's **Voice** button): play a sample of a natural voice, download it, and listen
6. **Calendar › Calendars › Sky & Earth:** switch on Moon, Planets and Holidays, then open the **Sky & Earth panel** beside the day view
7. **Photos:** open a photo and press **V** (or the size button in the top bar) to go through Fit, Fill, Fit width, Fit height and 100 %
8. **News:** tap a story; it opens in A-Browser, and the **‹ A-News** pill brings you back where you were

### 👋 Intro and setup
- **Every intro page has its own live settings**, applied as you touch them and saved the normal way:
  - **Home screen:** search bar, time and date, window bar, and **Choose apps**
  - **Widgets:** on or off, size, add a widget
  - **Edges:** edge handles on or off, **each handle's gestures to any action**, and the launcher's own handle
  - **Assist & Orbit:** on or off
  - **Arctolite Center:** on or off, its handle and top-edge scroll
  - **Looks:** **Match Windows**, **Light**, **Dark** or **OLED black** for the launcher **and every app**, and the accent colour
- **Choose your apps** is embedded as a page of the intro; on first run its answer is saved by setup and the full-screen picker isn't shown again
- **Setup only asks what the intro didn't cover** (pages you skipped); when the Looks or Edges pages were skipped, setup now has the look for every app and the edge handle editor
- **One look for every app:** the choice goes to the launcher, Files, Player, Photos, Browser, each app's saved settings, apps that are open, and apps you've never opened (they read it when they first start)

### 🏠 Home and the launcher
- **Page 1 order:** the five Arctolite folders first (**Media**, **Productivity**, **Internet**, **Reference**, **Utilities**), then **A-Files** and **A-AI**. **A-Browser** moves into **Utilities**. Layouts from before 3.1 are reordered once; your other tiles stay where they are
- **A folder's selection outline is no longer clipped** under the folder name or at the page edges
- **Arctolite shows again when you close an Arctolite app** you're using, instead of the window that was behind it. New setting: *Settings › General › Show Arctolite when an app closes*
- **Arctolite Center and the window switcher work over Arctolite's full-screen apps**; edge panels and Assist stay above them; Arctolite app windows are **listed in the window switcher** and are never mistaken for full-screen games
- **The A-Assist tile opens Assist's settings** (Edges › Assist): switch Assist on or off, choose which actions go on each page of its menu, reorder them, add, remove or reorder pages, or reset to the default menu. `Arctolite.exe --assist` does the same

### 🎨 Flat icons
- **Every Arctolite icon is redrawn flat, Material-style:** one solid, vivid tile colour per app, crisp flat white symbols with a single accent where it helps (yellow folder, red pin, orange calculator signs), snapped to the pixel grid. No gloss, bevel, shadow or gradient. The **A** badge is a flat white disc with a blue A (48 px and up)
- Home and the dock no longer draw a frosted squircle behind Arctolite's own icons; icon caches refresh by themselves

### 🧠 Arctolite AI
- **55 models** (up from 5): Gemma 3 (270M–27B), Qwen2.5 and Qwen3 (0.5B–32B, 30B-A3B), Llama 3.2 / 3.1, Hermes 3, SmolLM2 / SmolLM3, Granite 3.3 / 4.0, Phi-3.5 / Phi-4 mini / Phi-4, Mistral 7B, Ministral 3, Mistral Small 3.2, DeepSeek R1 distills, OLMo 2, Falcon3, EXAONE and gpt-oss 20B. Each is pinned by size and SHA-256 and runs with its own chat template
- **The Models sheet** shows **Recommended for this PC** first (from its memory and graphics card), then every family, with **badges** (*Recommended*, *Downloaded*, *In use*, *Large*…), parameters, context, memory needed and a **licence link**. **Large models** (20B+ or over 12 GB) are hidden behind **Show large models** and still downloadable with a confirmation. The full list is in [the AI page](docs/apps/ARCTOLITE_AI.md#tested-models)
- **Offline features** (*Settings › Offline features*): what works offline, and downloads with size, pause, cancel and remove:
  - **Offline tools:** **eclipses seen from a place**, sunrise and sunset, the moon, **days until** a date, **unit conversion** and the **periodic table**, all worked out on the PC
  - **Places:** US states, provinces, capitals and about 250 cities built in, plus a downloadable **GeoNames places pack** (every town of 15,000+ people, about 3 MB)
  - **Offline Wikipedia** through Kiwix files: top articles (**297 MB**), Simple English (530 MB), the top million (5.2 GB) or everything (**14.4 GB**). General questions are answered from it, cited as **Offline Wikipedia**; online, it backs up a web search that fails
  - With no network (or **Never use the internet** on), tools and search skip the internet and answers start with ***Answering offline***

### 🔊 Natural voices (Bible, Translate, AI)
- **63 natural Piper voices in 29 languages**, shared by Bible, Translate and Arctolite AI, with one **voice picker**: play a **sample** before downloading, **download** (the Piper engine comes with the first, 22 MB), delete, and set the **reading speed**. The voice is chosen per app and per language
- Each voice shows its **licence**; most are for personal use only (see [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md))
- Windows 11's **Natural** voices (Narrator's Aria, Jenny, Guy…) **aren't available to apps**: Windows only lets Narrator use them, so they can't be listed. The picker says so

### 📖 Bible
- **Import a Bible from an EPUB** (for example an **NKJV, ESV or NIV you bought**): *Translations › Import EPUB…* shows a **preview** with what was found before importing; chapters, search, notes, highlights, red letters and reading aloud all work with it. Footnotes and cross-references are left out
- **EPUBs with DRM can't be read:** Arctolite detects and explains it
- **Reading voice…** in the menu: natural voices and Windows voices per language, with speed

### 🌐 Translate
- **Inline Download buttons** (size, progress, cancel) in **Conversation** mode's bubbles and bar, and a named **Download** button in the text tab, when a language isn't on this PC yet
- **A voice is picked automatically for each language**; when there's none, Translate offers a natural one to download. The **Voice** button on each language picks another

### 📅 Calendar
- **Sky & Earth layers** (*Calendars › Sky & Earth*), each with a switch and colour: **Holidays** (US, UK by nation, Canada, Australia, Germany, France, Spain, Mexico and India computed on the PC; many more countries from Nager.Date), **Moon**, **Sun**, **Planets**, **Eclipses**, **Meteor showers**, **Seasons**, **Tides** (US coasts, NOAA) and **Weather history** (climate normals, Open-Meteo)
- **The Sky & Earth panel** beside the day view (or as a sheet): sunrise, sunset and twilight, the Moon, the planets tonight ("When can I see…?"), eclipses, meteor showers, seasons, tides, monthly normals and a **Zambretti forecast** from a **barometer** (a PC's barometer works offline; without one, Open-Meteo's pressure stands in, labelled)

### 📦 More apps
- **Photos:** view sizes **Fit**, **Fill**, **Fit width**, **Fit height** and **100 %** for the viewer and slideshows: a button in the top bar cycles them (also *More › View size* and **V**), remembered. Pinch, pan and swipe work on top
- **Music:** Now Playing's seek bar and volume sliders use the accent colour instead of white
- **Notes:** the Dark editor is a neutral near-black (**no more olive / yellow** page); OLED stays black. **Spell check is on by default** (once for older settings). Big **Undo** and **Redo** buttons in the top bar, and a floating pair in distraction-free mode
- **Reader:** a new reading theme, **Match app** (the default), follows the app's look; books on the old Light default move to it. Sepia, Dark and OLED stay
- **News:** tapping a story opens its page in a **new A-Browser tab** with a **‹ A-News** pill (and Back on the first page) that brings A-News back where it was and closes the tab. *Settings › Open stories in*: A-Browser or Reader view
- **Browser:** closing a tab you came to from A-News hands back to A-News instead of showing the launcher

### 🐛 Fixed
- Damaged or hostile offline Wikipedia (ZIM) files and Bible EPUBs can't exhaust memory or crash an answer; a ZIM file that fails to open is released (it stayed locked on Windows)

### Known limits
- 🆕 **3.1 is untested on Windows:** it was built and unit-tested on a Mac (3.0.1 has been confirmed working on Windows). The intro's live settings, the look for every app, natural voices, the barometer and offline Wikipedia are the parts most worth checking. Please open an issue, with the log (`%LOCALAPPDATA%\ArctoliteLaunch\Logs\arctolite.log`), if something doesn't work as described
- **Tides** are only for US coasts (NOAA stations within 50 km)
- **Qwen2.5 3B** and **EXAONE** models, and most natural voices, are **non-commercial / personal use** only; each shows its licence before downloading
- *Wikipedia: everything* (14.4 GB) is looked up by exact title only

## [3.0.1] - 2026-12-05

### 🐛 Fixed
- **Arctolite didn't start** ("Cannot set a property on object '#FFFFFFFF' because it is in a read-only state"). This was also why Arctolite Launch and Arctolite Home 2.5 never showed their window. The modern scroll bar (new in 2.5) kept Arctolite's shared white text colour in the app's resources, where Windows locks it; setting up the light/dark colours at start then tried to change that locked colour and failed. The scroll bar now gets its own copy of the colour (refreshed when light/dark changes), and a locked shared colour can no longer stop Arctolite from starting.

## [3.0.0] - 2026-12-05

**One exe, one name:** Arctolite Launch is now just **Arctolite**, a single `Arctolite.exe` (x64 and ARM64) with every Arctolite app built in. The separate app exes and Arctolite Home are retired. The looks are now **Light, Dark and OLED black**, following Windows until you pick one, and start-up is much harder to get stuck. Like 2.1 to 2.5, it was **built and tested on a Mac and hasn't been run on Windows yet**: please report anything that doesn't work as described.

### 👉 What to try first
1. **Open `Arctolite.exe`** (`Arctolite-x64.exe` or `Arctolite-ARM64.exe` from the release). On a PC with Arctolite Launch 2.x it takes over by itself: your layout, settings, shortcuts and pins carry over
2. **If the launcher doesn't appear within about 10 seconds, open `Arctolite.exe` again:** it ends a stuck copy and starts fresh. Or start it in safe mode on purpose: `Arctolite.exe --safe`
3. Still nothing? Please attach the log, `%LOCALAPPDATA%\ArctoliteLaunch\Logs\arctolite.log`, to an issue: start-up writes each step there
4. If you had single apps or Arctolite Home installed, say **Remove** to the one-time *Remove the separate copies?* question (your data stays)
5. Open a few apps from Home, or with `Arctolite.exe --music`, `--files`, `--ai`…
6. Switch Windows between light and dark mode (*Settings › Personalization › Colors*): Arctolite and its apps follow

### 📦 One exe: Arctolite.exe
- **Arctolite Launch is renamed Arctolite**, and it's **one exe, `Arctolite.exe`**, for x64 and ARM64, with all 25 apps built in. Each app opens from Arctolite: its tile on Home (or the dock, search, App Library), or `Arctolite.exe --<app>` (`--files`, `--player`, `--photos`, `--browser`, `--music`, `--notes`, `--reader`, `--calendar`, `--calculator`, `--weather`, `--camera`, `--clock`, `--mail`, `--news`, `--reminders`, `--whiteboard`, `--ai`, `--maps`, `--messages`, `--podcasts`, `--translate`, `--memos`, `--bible`, `--almanac`, `--edges`), with a file, address or link after it where the app takes one (`Arctolite.exe --files "D:\Photos"`)
- **The separate app exes (ArctoliteMusic.exe and the rest) and Arctolite Home are gone**, and with them Home's app manager (installing, updating and removing apps from GitHub). **"Arctolite Apps" is now just "Choose your apps"**: tick the apps you want on Home (*Settings › Application management › Choose Arctolite apps*)
- **Taking over from 2.x:** opening `Arctolite.exe` on a PC with an installed `ArctoliteLaunch.exe` closes it, installs `Arctolite.exe` in the same folder and moves everything over: the start-at-sign-in entry, Start menu and desktop shortcuts, taskbar pins, Open-with file types, the apps' `arctolite-…:` links (notifications) and the Apps & features entry. Then the old exe is removed. Settings, layout and every app's data stay where they were (`%LOCALAPPDATA%\ArctoliteLaunch` and `%LOCALAPPDATA%\Arctolite\<App>`)
- **Once, it offers to remove 2.4/2.5 single-app installs and Arctolite Home**: only their own install folders, shortcuts and Apps & features entries; **their data is kept** (the built-in apps already share it)
- Notifications, links, Edges, Arctolite AI's quick-ask and hand-offs between apps all run inside Arctolite now
- Updating is opening a newer `Arctolite.exe`: it replaces the installed copy and keeps every setting

### 🎨 Looks: Light, Dark and OLED black
- **Frosted and Gray are removed** from every app, Arctolite Center, Edges and the launcher, and so are the **See-through blur** home background, the blur strength and the frost slider. Bars, menus, sheets and toasts in app windows are solid
- The looks are **Light**, **Dark** and **OLED black**. Until you pick one, Arctolite and every app **match Windows' light or dark app mode** and follow it live; after picking, **Match Windows** goes back. The chooser shows the look in effect and says *Matches Windows* while it follows
- A saved Frosted or Gray look becomes *Match Windows*; a saved See-through blur background becomes the blurred Windows wallpaper (the default again)
- The accent stays **Arctolite blue (#15CEEB)** by default, shared by every app (Windows' accent or your own colour in *Settings › Appearance*)

### 🛟 Start-up safety
2.5.0 and 2.5.1's launcher didn't appear on some PCs. Now:
- **A start-up failure can't leave a windowless copy behind:** if Arctolite can't build its window it says so and quits, so the next start begins clean (in safe mode)
- **A running copy that's frozen, or not listening, is ended when you open Arctolite again**, and the new one starts. A copy that is only slow to start (less than 45 seconds old) is waited for, not ended
- **A hang while starting restarts Arctolite in safe mode** (once): if the window stops answering for 30 seconds before it first draws
- **A launcher that isn't on screen after starting is brought back**, on the primary screen if it was left off-screen
- **Safe mode:** after a start that never reached the screen, or with **`Arctolite.exe --safe`**: the plain blurred wallpaper, and the search-bar placement, page resume, what's-new and Edges left out for that session
- **Start-up steps are written to the log** (`%LOCALAPPDATA%\ArctoliteLaunch\Logs\arctolite.log`), so a start that goes wrong says where
- `Arctolite.exe --exit` with no copy running just ends

### ✅ Kept from 2.5
- Everything else in 2.5 stays: smart folders on page 1, the A-Center and A-Assist tiles, "A-Player" labels, the new icons, full screen with the window buttons in every app, the intro, widgets' customize sheet, and every app's features

### Known limits
- 🆕 **3.0 is untested on Windows:** it was built and unit-tested on a Mac. The takeover from 2.x (shortcuts, pins, file types) is the part most worth checking. Please open an issue on GitHub, with the log, if something doesn't work as described
- **Taskbar pins** to `ArctoliteLaunch.exe` are moved to `Arctolite.exe`; pins to the separate app exes go when those are removed. Pin the apps again from Arctolite if you like
- The id `ArctoliteLaunch` stays for the data folder, the single-instance lock, the taskbar identity and registry entries, so settings carry over

## [2.5.1] - 2026-12-05

### 🐛 Fixed (Arctolite Launch and Arctolite Home 2.5.1)
- Arctolite Launch 2.5.0 could start (edge handles appeared) without its window ever showing. Start-up steps now run independently, so one failing can't keep the launcher off the screen; if it isn't on screen 4 seconds after starting it's shown the safe way, and if the last start never reached the screen the next one uses the blurred wallpaper instead of the see-through background for that session. `ArctoliteLaunch.exe --safe` does the same on purpose. What went wrong is written to the log (`%LOCALAPPDATA%\ArctoliteLaunch\Logs\arctolite.log`).

## [2.5.0] - 2026-12-05

A clearer Frosted look, the Arctolite blue accent, full screen with the same window buttons in every app, new icons, a tidier Home with the Arctolite apps in smart folders, a new intro, and a long list of fixes and app updates (Bible's 44 translations, iPhone support in Messages, News' Popular feeds, pen settings in Whiteboard). Like 2.1 to 2.4, it was built and unit-tested on a Mac and **hasn't been run on Windows yet**: please report anything that doesn't work as described.

### 👉 What to try first
1. **Frosted:** in *Settings › Appearance › Frosted apps*, try each **Blur strength** (Light, Strong, Windows acrylic, Off) and move the **Frost** slider; the line underneath says what's active
2. **Home, page 1:** your Arctolite apps are now in the **Media**, **Productivity**, **Internet**, **Reference** and **Utilities** folders, with Browser, Files and AI loose beside them. Open an app from a folder, go back: the folder is still open
3. **Touch and hold a widget** (or right-click it): the new customize sheet, with size, style, colour and the widget's own settings
4. **Translate:** type *hola amigo* with *Detect language*; you get "Hello friend", or a clear message saying what's missing
5. **Bible:** press and hold a word and drag to select a few words, then **Copy** or **Share** (with the reference); and open the translations sheet for the 44 downloads
6. **News:** **+ › Popular feeds…**, and tap a few to follow them
7. **Whiteboard with a pen:** draw pressing lightly and hard, tilt the pen, then open **Pen settings…**
8. **Messages** with an **iPhone** (paired in Phone Link): open your conversations; if an iPhone still doesn't show, open **Diagnostics…** and **Copy diagnostics**, and attach it to an issue
9. **Settings › General › Show the intro again** for the new illustrated tour

### 🧊 Every app (Frosted, accent, full screen, icons, scroll bars)
- **Frosted is truly see-through:** no aurora colours anywhere any more. The window is the live blur of what's behind it, with no colour added; cards, bars and menus are neutral translucent black or white. If the blur is Off, or Windows refuses it, the window is a plain neutral gray
- **Blur strength:** **Light** (pure blur behind), **Strong** (acrylic blur behind with a near-clear neutral tint), **Windows acrylic** (Windows 11 22H2's own backdrop; it goes plain on inactive windows) or **Off**; and a **Frost** slider (0–80 %) that adds a neutral white or black haze for easier reading. Both are shared by every Arctolite app and change live in all of them. Windows sets the blur radius itself (DWMBlurGlass, if you have it installed, changes it)
- Frosted **always tries the live blur** when you pick it: battery saver, transparency effects turned off, Remote Desktop and software rendering only add a note to the **status line**, which says plainly what's active ("See-through: light blur (pure blur behind), frost 0%", or "Not see-through: solid gray because …")
- **Arctolite blue (#15CEEB) is the default accent**, with a one-time move off *Windows accent*; Windows' accent and your own colour are still in *Settings › Appearance › Accent color*. The standalone apps follow the launcher's choice. Music (no more Apple red), Podcasts, Bible and Translate now use the shared accent too
- **Full screen everywhere:** every app opens full screen, covering the taskbar, with **full screen**, **minimize**, **maximize / restore** and **close** buttons always at the top right, on their own layer (Now Playing in Music and Podcasts no longer covers them). Files, Browser, Photos and Player too. Leaving full screen gives a maximized window and is **remembered per app**; **F11** toggles. **Esc no longer leaves full screen** (it belongs to the app: closing a sheet, a menu, a search); Player's Esc still leaves video full screen for the moment
- **New icons:** bright, saturated 3D icons on vivid opaque tiles (a chunky symbol with real depth, a glossy top band) and a small Arctolite **A** badge from 48 px up; simpler pixel-grid drawings at 16–32 px. Windows and Home refresh their icon caches by themselves
- **Modern scroll bars** in every app: a slim rounded thumb, no arrows or gutter (the Files sidebar and every folder, view and search included)

### 🏠 Arctolite Launch and Arctolite Home 2.5.0
- **Every Arctolite app on page 1, in smart folders:** Browser, Files and AI loose, then **Media**, **Productivity**, **Internet**, **Reference** and **Utilities**. It's done once per layout (other tiles shift along, your own folders are left alone, hidden apps stay hidden); after that a newly added Arctolite app goes into its folder by itself, and an app you move out of its folder stays out
- **A-Center** (Arctolite Center) and **A-Assist** (switches Edges' Assist button on or off) tiles in Utilities
- Arctolite tiles are labelled **"A-Player"**, **"A-Memos"**… on Home, in the dock, folders, App Library, search and the app picker; searching the full name still finds them
- The **search bar is centred over the app grid** and spans exactly its icons (top or bottom), narrowing evenly if other top bar items are in the way
- The launcher **comes back on the page it was on** and **reopens the folder** you opened an app from, even after a restart; a folder you closed yourself stays closed
- **See-through blur** home background (*Settings › Background*): a live blur of your real desktop and windows behind the launcher, with Frosted's strength and frost. It's the new default, and Frosted users on the old blurred-wallpaper default are moved to it once
- **Sticky notes default to dark smoked glass**; notes still on the old frosted-blue default move to it once, colours you picked yourself stay
- **Touch and hold or right-click a widget** for a customize sheet with big buttons: size, style (glass, solid or see-through), note colour, clock format, temperature units, the widget's own settings, which page it's on, *Edit Home Screen*, *Add a widget…* and *Remove widget*
- **A new intro:** a full-screen, paged, illustrated walkthrough (home screen, widgets, edges, Assist and Orbit, Arctolite Center, looks) with page dots, Back / Next / Skip and an *All topics* index; swipe, use two fingers on the touchpad, the mouse wheel or the arrow keys. Replay it from *Settings › General › Show the intro again*. Upgrading asks once, **"See what's new?"**, and never forces it
- When the home screen shows, Arctolite Edges' Assist button (if it's on) is raised above it

### 🛠 Apps
- **Arctolite Music 1.3.0:** **Now Playing** measures its controls so the bottom row (lyrics, shuffle, repeat, Up Next) always fits, shrinking or hiding the artwork; the shared accent instead of Apple red
- **Arctolite Notes 1.3.0:** optional **Check spelling** (in Notes' settings, or *View: Toggle Spell Check* in the Command Palette): Windows' spelling checker in your keyboard language, red squiggles, suggestions on right-click or tap, *Add to dictionary* and *Ignore*; code-like words are skipped
- **Arctolite Reader 1.3.0:** the **Aa** Appearance panel (and other menus, sheets and toasts) is no longer overlapped by the reading bar
- **Arctolite Calculator 1.2.0:** going from the **converter back to the calculator** works again (it could leave no keys and the converter's narrow column)
- **Arctolite News 1.3.0:** **import** an OPML file or a single RSS / Atom `.xml` feed with the file picker or by **dropping** it on the window (a saved feed with no web address is shown as a local feed that doesn't update); **Export OPML…** (local feeds left out); **short, friendly feed names** everywhere (*Rename feed* too); **Popular feeds…**: 86 checked feeds in 9 topics (News, Tech, Apple, Gaming, Science, Sports, Business, Entertainment, Culture & design), tap to follow, tap again to unfollow, each topic in its own folder; the article view's header (back, name, tools) is fixed, and the list no longer shows through under it on Frosted
- **Arctolite Whiteboard 1.2.0:** new boards are **blank** by default (if you never picked a background, the old dots default moves to blank once; existing boards keep theirs); for pens: a **pressure** curve (*Sensitivity*), **tilt** that widens and lightens the line for shading (and broadens the highlighter), **barrel button erases**, a **Palm rejection** switch and a **Pen settings…** sheet. Mouse and fingers draw as before
- **Arctolite Podcasts 1.1.0:** readable text everywhere (the hard-coded purple is gone; the shared accent only for highlights, and filled buttons use readable text on it); Now Playing no longer covers the window's top bar
- **Arctolite Translate 1.1.0:** the greyed **"Translation" hint no longer passes for a result** when nothing came back: it shows only while the box is empty, and a failure clears the result and **says what went wrong** (a language not downloaded, the engine failing, an empty answer); a hung engine **times out** after two minutes and restarts; *Detect language* recognises Spanish greetings and prefers your downloaded languages in close calls
- **Arctolite Bible 1.1.0:**
  - **44 translations** to download: 20 in English and 24 in other languages, all public domain or openly licensed, each pinned by SHA-256 (from open-bibles, scrollmapper/bible_databases and Internet Archive snapshots of eBible.org); a new translations sheet groups them as *English*, *Other languages* and *Online & others*
  - The **ESV** online through Crossway's free ESV API with **your own key** from api.esv.org (non-commercial; a chapter at a time, at most 500 verses kept in memory, nothing on disk, with Crossway's copyright notice)
  - **NKJV, NIV, NLT, NASB, CSB, NET, NRSVue, AMP and The Message** are listed with why they can't be downloaded, and open the passage you're reading on **BibleGateway** or **YouVersion**
  - **Select words and lines** with the mouse, pen or touch (press and hold, then drag), with handles at both ends: **highlight** or **note** the verses it covers, **copy** or **share** the words with the reference (*John 3:16 (KJV)*), `Ctrl+C` too. Tapping a verse still selects the verse
- **Arctolite Messages 1.1.0:**
  - **iPhone support** through Phone Link: linked phones of any kind are found (Android or iPhone), every database in the phone's folder is tried, and when none holds the texts (Phone Link for iPhone), Messages **reads Phone Link's window** with UI Automation: read-only, without bringing Phone Link forward, and only while a Messages window is on screen. Sending works for iPhones too
  - A **Diagnostics…** sheet (in the settings menu and on the setup screen) with **Copy diagnostics**: what Messages can see of Phone Link, with no message text, numbers or names
  - Honest iPhone limits, said in the app: only messages sent and received while the iPhone was connected to the PC, no group conversations, no pictures or other media, no iMessage reactions or effects
- **Arctolite Edges 1.1.0:**
  - **Assist is off by default** (and switched off once for older settings): turn it on in *Edges › Assist* or with Home's **A-Assist** tile
  - Assist's menu **pages** with a two-finger touchpad scroll, the mouse wheel and one- or two-finger swipes, with page dots and a slide
  - Assist **stays above Arctolite Launch**: it isn't hidden by *Hide handles while Arctolite Launch is open* or the full-screen check
- Every other app (AI 2.3.0, Almanac 1.1.0, Browser 1.6.0, Calendar 1.3.0, Camera 1.3.0, Clock 1.2.0, Files 1.6.0, Mail 1.3.0, Maps 1.1.0, Photos 1.6.0, Player 1.6.0, Reminders 1.3.0, Voice Memos 1.1.0, Weather 1.2.0) gets the shared changes above: the clear Frosted, the accent, full screen with the window buttons, the new icon and modern scroll bars

### 🔄 Versions
- Launch and Home **2.5.0**; every app's minor version goes up by one: AI 2.3.0; Browser, Files, Photos and Player 1.6.0; Calendar, Camera, Mail, Music, News, Notes, Reader and Reminders 1.3.0; Calculator, Clock, Weather and Whiteboard 1.2.0; Almanac, Bible, Edges, Maps, Messages, Podcasts, Translate and Voice Memos 1.1.0

### Known limits
- 🆕 **Everything in 2.5 is untested on Windows:** it was built and unit-tested on a Mac (Translate's engine was also run in a headless browser there). Please open an issue on GitHub if something doesn't work as described
- **Frosted's blur** is drawn by Windows: transparency effects must be on, Windows may pause it on battery saver and often shows none over Remote Desktop, and *Windows acrylic* goes plain on inactive windows. Arctolite can't change the blur radius
- **Messages with an iPhone** depends on Phone Link's window as it looks today: a Phone Link update can change it. Only messages since the iPhone connected, no group chats, no media
- **Bible's ESV** needs your own free key from api.esv.org and the internet; the copyrighted translations are only links

## [2.4.0] - 2026-12-05

Eight new apps, Arctolite Edges over every app, and Arctolite Home as the Arctolite app manager. Like 2.1 to 2.3, it was built and tested on a Mac: none of the new parts have been tried on real Windows hardware by the developer yet, so please report anything that doesn't work as described.

### 👉 What to try first
1. **Choose your apps:** start Arctolite Launch 2.4 and tick the new apps you want on Home (upgrading from 2.3 asks once), or open **Arctolite Apps** in Arctolite Home and install a few
2. **Swipe in from the right edge** (a little inside it): the on-screen keyboard. Swipe in and hold for dictation; touch and hold the handle for **Orbit**
3. **Draw a C** starting on an edge handle: Arctolite Calendar opens. M opens Maps, W Weather
4. Press **`Ctrl+Alt+R`** and record a window, then open the video from the notification
5. **Translate:** download a language (36–120 MB), then try **Conversation** face to face
6. **Almanac:** today's Moon as it looks from where you are, and the next eclipse you can see
7. **Podcasts:** follow a show from Discover and download an episode
8. **Voice Memos:** record, then trim with the yellow handles
9. **Bible:** start *The Bible in a Year* and set its daily reminder
10. **Maps:** search a place, save it with the star, get directions
11. **Messages** (if your Android phone is paired with Phone Link): read a conversation and send a reply

### ✨ New apps (each built into Arctolite Launch and its own exe, version 1.0.0)
- **Arctolite Maps:** Google Maps' own website in a window built for fingers: a big search bar with recent searches and saved places, 56 px round zoom, my location, layers (satellite, terrain, traffic, transit, cycling) and save buttons, a directions sheet for driving, walking, transit and cycling, Street View, Home and Work, copy link and full screen. Google's cookie question is shown as it is and never answered for you. No account or API key (`ArctoliteMaps.exe "Brandenburg Gate"`, `geo:` links and coordinates work too)
- **Arctolite Messages:** your Android phone's texts as iPhone-style bubbles, through **Microsoft Phone Link**: conversations with avatars and unread dots, pinned conversations, swipe to mark read, pin or hide, blue and grey bubbles with tails and time headings, photos inline, big emoji, a new message to any contact or number, Windows notifications (while Messages or Arctolite Launch runs) and a setup screen that checks Phone Link step by step. It reads a copy of Phone Link's local store and sends by operating Phone Link's window for you
- **Arctolite Podcasts:** **Discover** Apple's top charts for your country or search the Apple Podcasts directory, follow shows (or any RSS address), new episodes with badges, **Listen Now**, resume, 0.5× to 3× speed (per show if you like), back 15 / forward 30, a sleep timer, chapters (Podcasting 2.0 and ID3), **Up Next**, show notes with tappable timestamps, downloads (automatically on Wi-Fi if you like) within a storage limit, OPML import and export, and Windows' media controls
- **Arctolite Translate:** offline translation on your PC with **Firefox Translations' engine** (Mozilla's Bergamot) and Mozilla's translation models: 59 languages, each paired with English (others go through English), downloaded once per language (about 36–120 MB, checked against Mozilla's SHA-256). Live translation as you type, detect language, speak, copy, share, favourites, **Translate a photo** with Windows' text recognition, and **Conversation** mode: a half of the screen per person (upside down for face to face), listening with Vosk or Windows speech recognition, translating and speaking the answer
- **Arctolite Voice Memos:** one tap to record, with a live waveform, timer and level meter, pause and resume, AAC or lossless WAV; a waveform to scrub, 0.5× to 2× speed, **Skip Silence** and **Enhance Recording**; **trim** with two yellow handles (the original goes to Recently Deleted, with Undo); rename, duplicate, favourite, copy the file or save a copy; **Recently Deleted** for 30 days; optional on-PC **transcripts** with Arctolite AI's Vosk engine (x64). Recordings are ordinary files in `Documents\Arctolite Voice Memos`
- **Arctolite Bible:** seven **public-domain translations** (KJV, WEB, BSB, ASV, Reina-Valera 1909, Lutherbibel 1912, Almeida 1911) downloaded the first time you use them, checked against a pinned SHA-256, then offline. Swipe through chapters, words of Jesus in red (KJV, WEB), highlights in five colours, notes, bookmarks, compare and side by side, full-text search, **Verse of the Day** shared as a picture, **reading plans** (the Bible in a Year, the New Testament in 90 days, Psalms and Proverbs in 31 days) with **daily reminders** that arrive with the app closed, reading aloud with Windows' voices, and notes exported as Markdown
- **Arctolite Almanac:** the Moon drawn for its phase as it looks from your place, illumination, age, moonrise and moonset, distance; sunrise, sunset, day length, every twilight and the golden hours; a calendar of moon phases with full moon names, supermoons and blue moons; **every solar and lunar eclipse for the next 20 years** with whether (and how much) you'll see it from your place; seasons, meteor showers and the planets tonight. Everything is computed on your PC (Jean Meeus' *Astronomical Algorithms*, checked against JPL, USNO and NASA in the tests); the place comes from Arctolite Weather or one you choose
- **Arctolite Edges:** edge handles, drawn gestures, Assist and Orbit over every app, plus the keyboard, dictation, text-field helper, handwriting and screen recording below. It stays in the notification area; Arctolite Launch runs it too (whichever starts first shows the handles, and they share the same settings)

### ✨ Arctolite Edges features
- **Edge handles:** up to 16 thin, see-through handles a few pixels inside any edge, each with its own position, length, thickness, touch width, colour, opacity and display. **Swipe in**, **swipe in and hold**, **long swipe in**, **slide along it**, **tap**, **double-tap**, **touch and hold** and **two-finger swipe** each run the action you pick, with a live label while you swipe (slide back to cancel). Touch, pen and mouse; never steals focus; hides in full-screen apps and games, while Arctolite Launch is open (optional) and while the PC is locked; multi-monitor and per-monitor DPI aware. The defaults: the right edge shows the keyboard (hold: dictation; long swipe: the gesture pad), the left edge goes Back (hold: previous app), sliding changes volume (right) or brightness (left)
- **Drawn gestures:** start on a handle (or open the gesture pad) and draw C, M, W, Z, S, a circle, a zigzag, a tick, ^, V, L, >, <, a triangle or X; C opens Calendar, M Maps, W Weather, S search, a circle Orbit, a zigzag a screenshot… **Record your own** by drawing it three times; a strictness slider; unclear drawings are ignored rather than guessed ($P point-cloud recogniser)
- **Assist:** a floating glass button like AssistiveTouch that snaps to the side, fades to 35 % when idle, remembers its spot on each display and steps aside from the text cursor; tap for a menu of up to nine actions per page, touch and hold for Orbit
- **Orbit:** a radial menu of 2–8 slices (each with an optional second ring) around your fingertip; touch and hold a handle or Assist and slide to a slice, or press **`Ctrl+Alt+O`** (changeable). It turns to the free side near edges and corners
- **Actions:** Start, Task View, desktop, quick settings, notifications, search, back, previous app, minimise / maximise / close, Windows Settings, screenshot, lock, sleep (asks first), brightness (built-in screens), volume and media keys, Arctolite Center and Launch, every Arctolite app, and the features below, in a big searchable picker. Settings import and export as one JSON file
- **On-screen keyboard:** an iPad-style Frosted keyboard that types into any app without taking focus: layouts for your input language, numbers, symbols, a number pad and emoji with recents; accents on hold, flick-down characters, a space-bar cursor, sticky Ctrl, Alt and ⊞, ". " on double space, automatic capitals, a clipboard row; docked, floating or split. It can show by itself in text fields (on by default on touchscreen PCs) and replace Windows' own touch keyboard (put back when you turn that off)
- **Dictation:** a mic pill that types each phrase into the field you're in, with voice commands (*comma*, *new paragraph*, *delete that*, *stop listening*…); Vosk offline on x64 (Arctolite AI's English model, downloaded once) or Windows speech recognition. Never types into password boxes
- **Text-field helper:** a small 🎤 / ✍ chip beside the focused text field in any app or web page, following focus with UI Automation without flicker; hides while you type on a hardware keyboard. On by default on touchscreen PCs
- **Handwriting:** a pad for pen, finger or mouse, read by Windows' own offline handwriting recognition, with suggestions and scratch-out, space, backspace and Enter gestures
- **Screen recording:** the whole screen, a window or a region, with system sound and / or the microphone, to MP4 (H.264 + AAC) in `Videos\Captures`, at 30 or 60 fps, with a countdown, pause, mic mute, a floating control that stays out of the video, and a notification with Open, Show in folder and Share. Start it with **`Ctrl+Alt+R`**, an edge action or Arctolite Center. Built only on Windows' own capture, transcoder and WASAPI: no third-party binaries
- **Arctolite Center's capture button:** Automatic (Screenshot and **Record** side by side when they fit), Screenshot, Screen recording or Both (*Arctolite Center settings › Capture button*); while recording it shows a red dot and the time, and a tap stops

### 🔄 Arctolite Home is the Arctolite app manager; Launch's app picker
- **Arctolite Apps** in Arctolite Home (the tile on Home, *Settings › Application management*, or `ArctoliteHome.exe --apps`): every Arctolite app with its icon, description, categories, installed and newest version and size, with **Install**, **Update**, **Open** and **Uninstall**, search and filters, **Update all** with pause, resume and cancel, and **What's new**
- Apps come from **GitHub releases**: each release carries an `arctolite-manifest.json` with every app's version, size and **SHA-256**, and every download is checked against it before it replaces anything. No sign-in. Each app is installed **per user, without administrator rights**, in `%LOCALAPPDATA%\Programs\Arctolite\<App>`, with a Start menu entry, an entry in Windows *Settings › Apps* and a tile on Home; updating asks the running app to close and keeps its data; uninstalling asks whether to keep the data
- **Checks for updates** once a day, never on a metered connection: *Install automatically*, *Tell me* (a badge and a toast) or *Never check*; *Stable* or *Pre-release* channel; **Install from folder…** works without the internet. On first start, **Choose apps to install**
- **Choose your apps** in Arctolite Launch: after the welcome screen every built-in app is a large tile, grouped by category and all ticked; untick the ones you don't want on Home (*Select all* / *Select none*). Change it later in *Settings › Application management › Choose Arctolite apps* (`ArctoliteLaunch.exe --choose-apps`). An unticked app is still built in and still opens from its switch, links and notifications
- **New apps in an update are offered once** with a small *New apps* prompt instead of appearing by themselves: upgrading from 2.3 offers the 8 new apps and leaves your Home as it was
- *Settings › Application management › Arctolite Apps* in Arctolite Launch installs standalone copies of the apps the same way
- `tools/Release/make_release.py` makes a release folder with the manifest, `SHA256SUMS.txt` and release notes; see `docs/RELEASING.md`

### 🔄 Changed
- **Arctolite AI 2.2.0:** its speech engine can load another language's Vosk model or Windows speech language, so Arctolite Translate can listen with it; Arctolite Edges' dictation and Voice Memos' transcripts use its English Vosk model. Nothing changes in Arctolite AI itself
- Launch and Home 2.4.0; the eight new apps 1.0.0; the other apps keep their versions (their code didn't change)
- `docs/features/INPUT_AND_RECORDING.md` is now part of `docs/apps/ARCTOLITE_EDGES.md`

### Known limits
- 🆕 **Everything new in 2.4 is untested on real Windows hardware by the developer:** it was built and unit-tested on a Mac. Please open an issue on GitHub if something doesn't work as described
- **Arctolite Messages is unofficial** and depends on Microsoft Phone Link: Phone Link has no public API, so Messages reads a copy of its local message store and sends by operating its window. Phone Link must be installed, paired with an Android phone and running, and a Phone Link update could break reading or sending until Messages is updated. Text only (no sending pictures); read marks aren't synced to the phone; Phone Link doesn't keep iPhone messages on the PC
- **Arctolite Maps shows Google's website** as it is, in WebView2, under Google's terms; while a sheet or the suggestions are open the map is a still picture, and Google may refuse sign-in inside embedded browsers
- **Arctolite Translate's speech recognition:** Vosk listens offline only on x64 PCs and for 18 languages plus English; for the others, and on ARM64, it needs Windows speech recognition, which needs *Online speech recognition* on (Settings › Privacy & security › Speech) and the language's speech pack. Translations between two non-English languages go through English. Translating needs WebView2
- **Emoji are monochrome:** WPF (Windows' classic desktop UI) draws emoji in outline, in Messages, the keyboard's emoji page and elsewhere
- **Injected keys don't reach apps running as administrator** (a Windows rule): Edges' shortcuts like Back or Show desktop, the on-screen keyboard, dictation and handwriting can't type into them
- **Windows' own edge swipes** may still react next to an edge handle; Edges explains how to turn them off but never does it for you. Brightness actions work on built-in screens only
- **Arctolite Apps** reads GitHub's public release list without signing in (about 60 checks an hour per network); apps register their file types, links and notifications the first time they start, not at install
- Voice Memos' Enhance and cutting out the middle are offered for recordings up to 45 minutes; Podcasts doesn't read feeds over 40 MB; Almanac's rise and set times are for a flat horizon at sea level

## [2.3.2] - 2026-12-05

### 🔄 Changed
- **See-through icons:** every app icon's glass is now genuinely translucent, so your wallpaper shows through the aurora sky (the rim, the symbol tile and the "A" stay strong so each icon reads on any background)
- **Even bigger app symbols with a stronger shadow:** the symbol tile fills about four-fifths of the icon, the symbol most of the tile, with a darker shadow under the tile and a crisp dark edge under the white symbol for contrast
- Every app's version goes up by a patch (Launch and Home 2.3.2, Arctolite AI 2.1.2)

## [2.3.1] - 2026-12-05

### 🔄 Changed
- **Bigger app symbols in every icon:** the calendar, calculator, clock and other symbols now fill a much larger frosted tile with a soft drop shadow, with the "A" peeking over the top, so each app is easy to recognise on Home
- **Arctolite Launch and Home:** app icons default to the **Native** shape (existing setups switch once; a later choice sticks), the **note widget is frosted blue** instead of yellow (notes on the old default switch; a colour you picked stays), and **widgets have more room between them** (36 px instead of 20 px; a gap you set yourself stays)
- Every app's version goes up by a patch: Launch and Home 2.3.1, Arctolite AI 2.1.1

### 🐛 Fixed: Frosted
- **Frosted is now every app's default**, on every PC. 2.3.0 decided whether a PC was "fast enough" by reading the graphics tier before Windows had reported it, so nearly every PC kept Dark. Every app (and Arctolite Launch's own appearance, with Arctolite Center) still on Dark or OLED black switches to Frosted once; Light and Gray stay, and choosing Dark again afterwards sticks
- **Real, clearly visible blur:** the tint over the blur was so strong (about 70% deep blue and teal) that windows looked like a blue-green gradient. Dark frosted glass is now about 40% tint and light frosted glass 50%, with a faint (≈10%) aurora wash; cards and bars are translucent
- **New "Frosted blur" option** (Automatic / Acrylic / Blur / Off) in Settings › Appearance and in every app's look settings, shared by all apps. Automatic uses Windows' plain blur behind the window, which works on Windows 10 and 11 and stays while the window is inactive; Acrylic uses Windows 11's own backdrop. A line under the option says what the PC actually got ("Live blur: blur behind", or why it fell back to the plain gradient), and each window writes the details to the log
- **Calculator in Frosted:** the keys (white or gray on pale glass) could vanish into the window; they're now nearly opaque with a fine outline in both light and dark Frosted, and the history list no longer lets the keypad show through it
- Menus, sheets and notices inside Frosted windows are one translucent layer instead of the launcher's wallpaper glass

## [2.3.0] - 2026-12-05

A look-and-feel update for every app: new icons, a frosted-glass look, a Gray look, and Arctolite AI made for touch. Built and tested on a Mac; the visuals haven't been seen on Windows by the developer yet, so please report anything that looks wrong.

### ✨ Added
- **New icons for every app:** a frosted glass tile over northern lights and snowy mountains, with a big "A" above each app's own symbol (Launch is the big A with an aurora arc). Every size from 16 to 256 px is drawn on its own, with simpler shapes at small sizes, and the apps now show these images directly, so icons are sharp in the taskbar, Alt+Tab, Start, Home and the dock
- **Five looks in every app**, in the same order everywhere: **Frosted**, Light, **Gray**, Dark and OLED black
- **Frosted** (the new default where the PC can run it smoothly): a real blur of what's behind the window with a faint northern-lights tint — acrylic on Windows 11 22H2+, blur-behind on Windows 10 — falling back to a plain aurora gradient on battery saver, with transparency effects off or over Remote Desktop. It follows Windows' light/dark app setting. On PCs without hardware graphics or with fewer than 4 processor threads the default stays Dark (Frosted can still be chosen)
- **Arctolite AI 2.1.0, made for touch:** one **Focus ▾** button (Web, News, Academic, Reddit, YouTube, Code, Wikipedia) and one **Time ▾** button instead of a row that had to be scrolled; the composer's buttons wrap instead of hiding off the edge, and narrow windows fold the rest into **More ▾**. Everything that needed a right-click now has a visible **⋯** button and opens with a press and hold; menu rows are bigger; sheets close when dragged down; pictures can be pinched to zoom
- **Sideways scrolling that works with touch and touchpads** in Arctolite AI, Files, Browser, Calculator, Whiteboard, Notes, Weather and Reader: drag with a finger, swipe with two fingers, or use the wheel over a sideways strip

### 🔄 Changed
- **Arctolite Launch and Home open full screen right after sign-in**, like a desktop (Settings › Startup behavior › "Open full screen right after sign-in"; existing setups are switched once — turning it off afterwards sticks)
- Apps still on the old default look move to Frosted once when the PC can run it (an explicit Light, Gray or OLED choice stays)
- Every app's version goes up: Files, Player, Photos and Browser 1.5.0; Music, Notes, Reader, Calendar, Camera, Mail, News and Reminders 1.2.0; Calculator, Weather, Clock and Whiteboard 1.1.0; Arctolite AI 2.1.0

### Known limits
- On Windows 11 a frosted window turns solid while it isn't the active window — that's how Windows draws this blur
- On some Windows 10 PCs, dragging or resizing a frosted window can lag; choose Dark there if it does
- Arctolite Player's Light look keeps white text over the video

## [2.2.0] - 2026-12-05

A big update for **Arctolite AI**, now 2.0.0: more models, 45 built-in tools, better search, voice chat and links to the rest of the suite. Like 2.1, it was built and tested on a Mac and hasn't been tested on Windows by the developer yet, so please report anything that doesn't work as described.

### ✨ Added: Arctolite AI 2.0.0
#### Models
- **Five models to choose from**, each downloaded when you pick it and checked against a pinned SHA-256: **Gemma 3 1B** (806 MB, still the default), **Gemma 3 4B** (2.5 GB, plus an 851 MB vision part) which can **look at pictures**, **Qwen3 4B Instruct** (2.5 GB), **Qwen3 4B Thinking** (2.5 GB), which always thinks step by step first, and **Qwen3 1.7B** (1.3 GB) with **thinking you can switch on**. Your own `.gguf` still works
- A **model picker** in the top bar and a **Models** sheet: download with progress, pause and cancel, use, delete, and a warning when the PC has less free memory than a model needs. Google's Gemma Terms of Use are shown before a Gemma model is downloaded; the Qwen3 models are Apache-2.0
- **Answer with another model** for one question (`Ctrl+M`) or again under an answer, and **compare** two answers side by side. An answer keeps its versions (‹ 1/2 ›)
- Each answer says which model wrote it

#### Built-in tools
- **45 tools** that answer before (or instead of) the model, each with its own switch in **Settings › Tools**. Type `/` in the empty box (or press `Ctrl+/`) for the list, or start a question with a command, like `/weather Paris`
- **Math and money:** calculator `/calc`, scientific `/sci`, units `/convert`, percentages and tips `/percent`, loans and interest `/loan`, BMI `/bmi`, Roman numerals `/roman`, random numbers and dice `/random`, currency `/currency`
- **Time:** date calculator `/date`, world clock `/time`, public holidays `/holiday`
- **Weather, sky and science:** weather `/weather`, air quality `/air`, sunrise and sunset `/sun`, moon phase `/moon`, earthquakes `/quake`, NASA images `/nasa`, scientific research `/research`, arXiv papers `/arxiv`, citations `/cite`
- **Reference and places:** Wikipedia `/wiki`, dictionary `/define`, books `/books`, news headlines `/news`, places and distances `/place`, country facts `/country`
- **Data:** economic figures `/econ`, market quotes `/stocks`, CSV analysis `/csv` and spreadsheet calculations `/xlsx` (on an attached file)
- **Developer and text:** hashes `/hash`, UUIDs `/uuid`, passwords `/password`, encode and decode `/encode`, JSON `/json`, text tools `/text`, QR codes `/qr`, colours `/color`, number bases `/base`, GitHub repositories `/github`, Python packages `/pypi`, JavaScript packages `/npm`, website info `/site`, IP address `/ip`
- **Instant answers** need no model at all and appear at once: calculator, scientific, units, percentages, loans, BMI, Roman numerals, random, number bases, dates, world clock, moon, sunrise and sunset, currency, citations, hashes, UUIDs, passwords, encoding, JSON, text tools, QR codes, colours, market quotes and IP address. The others give the model a short source it cites like a web page
- **Market quotes** (delayed, from Yahoo Finance's unofficial chart data; information only, not investment advice) and **IP address lookup** (ipify and ipwho.is) are **off until you turn them on**
- Data comes from keyless public services: Open-Meteo, Wikipedia and Wikidata, the Free Dictionary API, OpenStreetMap Nominatim, Nager.Date, OpenAlex, arXiv, Crossref, Open Library, the USGS, NASA's image library, FRED, the World Bank, Frankfurter (ECB rates) and open.er-api.com, GitHub, PyPI, npm and well-known RSS feeds. Every request names Arctolite AI in its User-Agent, and a service that asks it to slow down is left alone for a while
- A **home place** for weather questions that don't name one (otherwise your place in Arctolite Weather is used)

#### Search
- **Focus modes:** Web, News, Academic (OpenAlex and arXiv), Reddit, YouTube, Code (Stack Overflow, GitHub, MDN, Microsoft Learn and the Python docs) and Wikipedia, per question or as the default
- A **time filter** (past day, week, month or year), **preferred sites** (searched first and ranked higher) and **blocked sites** (never read or cited)
- **Pictures** for web and news questions, from Wikimedia Commons and Openverse, loaded only when shown
- **Ask about a page:** paste a web address, alone or with a question ("summarise https://…"), and it reads that page instead of searching. YouTube videos are read from their transcript or description, Reddit threads from their comments, Stack Overflow and Wikipedia through their own APIs
- **Follow-ups reuse sources:** a short follow-up ("and in 2023?") is answered from the previous answer's pages when they cover it; otherwise it searches again with the earlier topic
- **Injection protection:** sentences in pages and files that try to give the model orders are removed before it reads them
- **Provider health** in settings (last success, cool-down and why) and **Try every provider again**; bot-check pages are recognised and skipped

#### Your files
- **Search my files:** pick folders in **Settings › Search my files** and they're indexed in the background (only new and changed files; up to 5,000 files of up to 20 MB). The **My files** chip in the question box searches them
- The library reads **more document types:** PDF, Word, Excel, PowerPoint (.pptx), OpenDocument text (.odt), ePub, email (.eml), RTF, web pages, text, Markdown, CSV and TSV, JSON, XML, YAML, INI and log files. Attaching a file to a question takes all of these too
- **Page citations:** a cited PDF opens in Arctolite Reader at the page the passage came from
- **Long-document summaries:** a summary of a long document is made part by part (up to 8 parts), so the whole document is covered, not just its start

#### Voice
- **Read aloud uses Windows' own voices by default:** nothing to download, the word being read is highlighted, with speed and pitch
- **Natural Piper voices** are now optional, **fixed** (pinned to voice files that work with the Piper build Arctolite AI uses) and **relicensed**: the public-domain **Linda** (LJ Speech, the default), **Kristin**, **Norman**, **John** and **Cori** (British English), plus **Lessac**, **Amy** and **Ryan**, which are for non-commercial or research use only. **Alan** is gone (all rights reserved). Each voice's licence is shown in settings
- **Read answers aloud as they're written**, starting with the first sentence
- **Voice chat** (`Ctrl+Shift+V`): a spoken conversation with a live transcript. It answers when you stop speaking (a pause of 0.5 to 2 s), Space interrupts, `M` mutes, and "goodbye" or `Esc` ends it. **Interrupt by talking** is optional (best with headphones)
- **Push-to-talk:** hold the microphone button while you speak
- An optional **wake phrase**, "Hey Arctolite", while the window is open (Vosk on x64; Windows' on-device phrase recognition on ARM64)

#### Suite
- **Tools for your apps:** *My calendar* (Arctolite Calendar, subscriptions included), *My reminders*, *My mail* (what Arctolite Mail has already downloaded; it never signs in), *My notes*, *My feeds* (Arctolite News), *Weather here* (your place in Arctolite Weather) and *Now playing* (Arctolite Music)
- **Actions you confirm:** "remind me to call mum at 6" offers a reminder, event or note, and nothing is saved until you tap **Confirm**. Every answer's menu has **Save to Notes**, **Make a reminder** and **Add to calendar**
- **Ask Arctolite AI** in other apps: Browser (ask about, summarise or translate the page), Reader (ask about or summarise a book, explain a selected passage), Mail (summarise an email, draft a reply), News (ask about or summarise an article), Notes (ask about, improve or translate the selection), Files (ask about a file or picture), Photos and Camera (ask about a picture)
- **Quick-ask bar:** a small bar at the top of the screen that answers right there (`Ctrl+Alt+A` by default; or `Ctrl+Shift+Space`, `Win+Alt+Space`). `Ctrl+Alt+V` asks about the text or picture on the clipboard. Its questions are kept in a chat called "Quick questions"
- **Spotlight answers:** in Arctolite Launch's search, a short answer under **Ask Arctolite AI** while the model is already loaded
- **Morning briefing** (off by default): the weather at your place, today's events, reminders due and the top stories of your feeds, at a time you choose, with a notification
- **Watched topics:** up to 20 topics searched every 6 hours, daily or weekly, with a notification when new pages turn up
- The quick-ask bar, the briefing and watched topics work while Arctolite Launch or Arctolite AI is running; nothing runs otherwise

#### Chat
- **Private chats** (`Ctrl+Shift+N`): nothing is saved, not even caches of your documents
- **Branches:** touch and hold a question for **Edit as a new branch**; the original conversation stays
- **Prompt presets** (Summarise, Explain simply, Rewrite, Translate to…, Email reply, Key points, Pros and cons), which you can edit, add to and reorder
- **Slash commands** for the tools; `↑` in the empty box edits the last question; `Ctrl+Enter` sends in multi-line mode
- **Continue** carries on an answer that was stopped or cut off
- **Thinking models** show their reasoning in a folded **Thought for N s** section; it's never read aloud
- **Follow-up questions** as chips under an answer, and a **citation check** that points out sentences without a source and hides citation numbers that don't exist
- **Maths:** LaTeX in answers is shown as readable maths
- **Pictures:** attach up to 4 with the picker, by drag and drop or pasting, from Arctolite Camera or from a Windows screen snip; they're scaled down to 1,280 px before the model looks at them
- The question box **stays above the touch keyboard**
- **History:** folders and tags, and export a chat as Markdown, to Arctolite Notes or as a PDF

#### Performance and privacy
- **Battery saver** (on battery, by default): fewer threads, fewer pages read, no follow-up suggestions, and the model is unloaded sooner
- **Compact memory** (on by default) keeps the model's working memory about half the size, so an **8K context** fits on 8 GB PCs
- **Test speed** times the processor and the graphics chip and says which to use; **Fast mode** reads 3 pages, and less of each
- **Draft model:** Gemma 3 1B can draft for Gemma 3 4B (faster on some PCs). **Keep vision loaded** and **Load the model when Arctolite AI opens** (on by default)
- A **network log** of the last 500 requests Arctolite AI made: when, why, to which site and how much
- **Never use the internet:** one switch for no search, no online tools and no downloads
- **Delete chats automatically** after a while you choose (pinned chats are kept)
- **Lock Arctolite AI** with Windows Hello or the app-lock PIN, when it opens and after a while in the background
- **Local API:** other programs on this PC can use the model through an OpenAI-compatible server on `127.0.0.1` (port 8790 by default), with a key. Off by default
- Settings are now in sections; settings from 1.0 carry over

### ✨ Added: other apps
- **Arctolite Browser 1.4.0:** *Ask Arctolite AI about this page*, *Summarise page* and *Translate page with Arctolite AI* in the page menu
- **Arctolite Reader 1.1.0:** *Ask Arctolite AI* in the reading bar (explain or ask about the selected text, ask about or summarise the book) and in a book's menu on the shelf; `file.pdf#page=N` opens a PDF at that page
- **Arctolite Mail 1.1.0:** *Summarise this email* and *Draft a reply with Arctolite AI* in a message's ⋯ menu
- **Arctolite News 1.1.0:** *Ask Arctolite AI about this article* and *Summarise with Arctolite AI*
- **Arctolite Notes 1.1.0:** *Ask Arctolite AI*, *Improve Writing* and *Translate* for the selection (right-click or the Command Palette) and *Ask Arctolite AI about this note*
- **Arctolite Files 1.4.0:** *Ask Arctolite AI about this file* (or picture) in a file's menu
- **Arctolite Photos 1.4.0:** *Ask Arctolite AI about this photo* in the viewer's menu
- **Arctolite Camera 1.1.0:** *Ask AI about this picture* on the "Photo saved" message and in the last shot's menu (right-click)
- **Arctolite Music 1.1.0:** Arctolite AI can say what's playing
- **Arctolite Calendar 1.1.0** and **Arctolite Reminders 1.1.0:** Arctolite AI can read your events and reminders and add new ones after you confirm; their notifications open the right app even when the item was added from ArctoliteAI.exe
- **Launcher (Arctolite Launch and Home 2.2.0):** Spotlight answers under *Ask Arctolite AI* (Launch), and Arctolite Launch runs the quick-ask bar, morning briefing and watched topics

### 🔄 Changed
- Arctolite AI: `Ctrl+/` now opens the tools list; the keyboard shortcuts moved to `F1` (or `Ctrl+Shift+/`)
- Arctolite AI: pictures you attach are copied into its data folder's `images` folder, so old chats still show them

## [2.1.0] - 2026-12-04

A new app: **Arctolite AI**, the 19th in the suite. It's new and hasn't been tested on Windows by the developer yet, so please report anything that doesn't work as described.

### ✨ Added: Arctolite AI 1.0.0 (new; built into Arctolite Launch and its own exe)
- **A private AI on your PC:** Google's **Gemma 3 1B** Instruct (Q4_K_M) running in llama.cpp's `llama-server` (build b13002) on `127.0.0.1`, with a 4,096-token context and answers written as they're generated. No account, no cloud, no telemetry
- **First-run setup:** shows Google's **Gemma Terms of Use**, then downloads llama.cpp for this PC and the 806 MB model once, resuming after interruptions and checking SHA-256. Or use your own `.gguf` model
- **Web search with fallback:** Google → DuckDuckGo → Bing → Brave → Startpage → Yahoo → Yandex, plus the optional **DonSeTch** and **websearch** (xynehq) command-line tools when installed. CAPTCHA, consent, JavaScript and rate-limit pages are detected and the site is skipped with a growing, remembered cool-down; nothing is bypassed. Order and on/off per site in settings
- **Answers with sources:** the top 5 results are read in parallel, their readable text extracted, the best passages picked with **BM25**, then **one** streamed model pass writes the answer with clickable **[n] citations**, a sources strip and a step indicator. Searches and pages are cached for reuse
- **Documents:** attach or drop up to 5 PDF, Word (.docx), Excel (.xlsx), text, Markdown, CSV or HTML files and ask about them
- **History:** chats saved on this PC in SQLite, pinned and grouped by date, with full-text search (FTS5), rename, pin and delete with undo
- **Speech:** dictation with **Vosk** (offline, x64) or Windows' dictation (ARM64), and **Read aloud** with **Piper** in four voices (Lessac, Amy, Ryan, Alan), each downloaded the first time it's used
- **Settings:** context size, threads, **Vulkan** GPU option for Intel UHD / Iris Xe (falls back to the processor), keep loaded or unload when idle, answer length and style, your own instructions, safe search and region; a **resource monitor** shows the model's memory and processor use
- Keyboard shortcuts: `Ctrl+N`, `Ctrl+K`, `Ctrl+L`, `Ctrl+Shift+S`, `Ctrl+,`, `Ctrl+/`, `Esc`, `F11`
- Gemma 3 1B is small and can state wrong facts, especially without web search: check the cited sources, or choose a bigger model (such as Gemma 3 4B) if your PC has the memory

### ✨ Added: launcher (Arctolite Launch and Home 2.1.0)
- **Ask Arctolite AI** in search (Arctolite Launch): type a question and pick the row to have it answered in Arctolite AI
- Arctolite AI is added to Home once, like every app that arrives in a later version

## [2.0.0] - 2026-12-04

LaunchGlass is now **Arctolite**: a touch-first, iOS-style app suite with a launcher and 16 apps. This is a big release and the new parts haven't had much time on real Windows PCs yet, so please report anything that doesn't work as described.

### 🏷 Renamed
- **LaunchGlass** → **Arctolite Launch** (`ArctoliteLaunch.exe`), **Glass Home** → **Arctolite Home** (`ArctoliteHome.exe`)
- **Glass Files / Player / Photos / Browser** → **Arctolite Files / Player / Photos / Browser** (`ArctoliteFiles.exe`…)
- **Glass Center** → **Arctolite Center**. *Liquid glass*, the *Glass* slider and the *glass plate* icon shape keep their names: they describe the material
- New icons for every app, and release downloads named `Arctolite<App>-x64.exe` / `Arctolite<App>-ARM64.exe`

### ↪️ Moving from LaunchGlass
- The first start of Arctolite Launch (or Home) **quietly uninstalls LaunchGlass** (or Glass Home), keeping your settings, and **moves your settings, layout, custom icons and backups** from `%LOCALAPPDATA%\LaunchGlass` to `%LOCALAPPDATA%\ArctoliteLaunch` (`GlassHome` → `ArctoliteHome`). Portable copies rename their data folder too
- **Old backups still restore**
- The standalone Glass Files, Player, Photos and Browser **move their settings** to the Arctolite apps by themselves
- If LaunchGlass was installed, Arctolite Launch installs itself in its place with the same Start menu and desktop shortcuts and the same start-at-sign-in choice. Pictures, videos and music you had set to open with Glass Photos or Glass Player keep opening, now in Arctolite Photos and Player. **Taskbar pins** to LaunchGlass point at the old exe: unpin it; Arctolite Launch offers to pin itself again

### ✨ Added: launcher (Arctolite Launch and Home 2.0.0)
- **Every Arctolite app on Home** (Launch): the first start adds all 16 built-in apps to Home, and Arctolite Browser to the dock. Delete any you don't want and it stays deleted; apps that arrive in a later version are added once
- **Spotlight-style search:** quick answers (calculator, unit conversions, currency with daily cached rates from open.er-api.com), Windows **Settings pages**, **files and folders** from the Windows Search index and a **Search the web** row; Enter runs the top result, recent searches when empty; each kind can be switched off in Settings › Advanced › Search
- **App Library** (Settings › Layout): an iPhone-style page after the last one, with category folders, an A–Z search and a locked **Hidden** folder
- **Custom icons:** *Change icon…* with your own PNG, ICO, WebP, GIF, JPEG, BMP or TIFF (or an exe's icon), transparency kept; **Keep as is (no shape)**; **icon pack folders** for every app at once; reset one or all
- **Hide and lock apps:** *Hide app* and *Lock app…* with **Windows Hello** or an **app-lock PIN** (4–8 digits, stored only as a salted PBKDF2 hash); the hidden-apps list can need unlocking too; new **Settings › Privacy**
- **New widgets:** **System Monitor** (replaces CPU & Memory: CPU sparkline, memory, drives, network, GPU), **Bluetooth Batteries**, **Countdown**, **Rainmeter Skin** (renders `.ini` skins without Rainmeter) and **Windows Widgets** (opens Windows' board)
- Arctolite Launch hands upcoming **alarms, event alerts and reminders** to Windows at every start, so they keep ringing even when Clock, Calendar or Reminders haven't been opened for a while

### ✨ Added: new apps (1.0.0, each built into Arctolite Launch and its own exe)
- **Arctolite Music:** albums, artists, songs, genres and playlists, Now Playing with synced `.lrc` lyrics and Up Next, gapless playback, media controls
- **Arctolite Notes:** self-saving quick notes and a Sublime-style editor with tabs, Goto Anything, Command Palette, multiple carets, minimap and hot exit
- **Arctolite Reader:** a shelf for PDFs, ePub, text and Markdown; themes, fonts and layouts; contents, bookmarks and search (PDFs too)
- **Arctolite Calendar:** Day, Week, Month and Year views, repeats and time zones, ICS subscriptions and holidays, import and export, Windows alerts
- **Arctolite Calculator:** the iPhone keypad, scientific keys, history tape, unit and currency converter
- **Arctolite Weather:** places you swipe through, hourly and 10-day forecasts, air quality and more, animated radar, moving skies (Open-Meteo, RainViewer)
- **Arctolite Camera:** photo, video and QR code modes, self-timer, grid, torch flash, QR and barcode scanning
- **Arctolite Clock:** world clock, alarms that ring with the app closed, stopwatch, several timers
- **Arctolite Mail:** Gmail, Outlook.com, Yahoo, iCloud and IMAP accounts, conversations, swipe actions, live inbox, safe message view, compose with drafts and attachments
- **Arctolite News:** feeds by site name, starter packs, OPML, cards or list, reader view, rules
- **Arctolite Reminders:** lists and smart lists, quick add in plain English, subtasks, swipe actions, Windows notifications with *Mark as completed*
- **Arctolite Whiteboard:** endless pen and touch board with shapes, sticky notes, pictures, palm rejection, undo and PNG export

### ✨ Added: Arctolite Files 1.3.0
- **Tabs** (each with its own folder, history and view; reopened next time), **column view** with a preview pane, **colour tags** (optionally kept inside files on NTFS) with a Tags section in the side bar
- **Folder sizes** in the list and column views, **instant search** with Everything or the Windows Search index
- **Tools:** batch rename with preview (also `F2` with several selected), duplicate finder, storage map, file hashes, open terminal here
- **Undo** (`Ctrl+Z`) for moves, renames and deletes

### ✨ Added: Arctolite Player 1.4.0
- **Touch gestures:** swipe for brightness and volume, swipe to seek, double-tap the sides to skip, hold for 2× speed
- **Resume** with *Ask / Always / Never* and a *Start over* pill; **chapters** with seek-bar ticks; **Skip intro** from chapter names or an intro you mark per folder
- **Playlist and Up next** queue with *Play next*, reorder, shuffle and `.m3u8`; an *Up next* card near the end
- **Subtitles:** delay, size, colour, background, position, text encoding, and downloads from **OpenSubtitles.com** (your own free API key)
- **Sound:** equalizer with presets, night mode, audio delay. **Picture:** brightness, contrast, saturation, hue, gamma, deinterlacing, hardware decoding switch, rotate 90°

### ✨ Added: Arctolite Photos 1.3.0
- **HEIC / HEIF / AVIF, JPEG XL and camera RAW** without Windows' Store extensions (built-in ImageMagick decoder); RAW previews developed when you zoom in
- **Live Photos** and **Pixel / Samsung motion photos:** a LIVE badge, press and hold to play
- **Compare two photos** side by side with linked zoom, swap and a movable divider

### ✨ Added: Arctolite Browser 1.3.0
- **Find on page**, a **downloads** list with pause and resume, **translate** pages and selections, **picture in picture**
- **Tab groups**, **pinned tabs**, **sleeping tabs**, **close tabs automatically**, **reopen closed tabs** (`Ctrl+Shift+T`), **pull to refresh**

### 🔄 Changed
- The **CPU & Memory** widget is now **System Monitor**
- Hidden apps moved from Settings › Application management to the new **Settings › Privacy**
- Arctolite Player: a finger double-tap on the left or right third now skips; the middle still toggles full screen (the mouse is unchanged)
- `Ctrl+Shift+T` in Arctolite Browser now reopens the last closed tab (`Ctrl+Shift+N` is a private tab)
- Every app except Photos (and Launch) leaves ImageMagick's native library out, keeping those exes smaller

### 📝 Known limitations
- Windows Widgets board widgets can't be hosted (the widget opens the board); Rainmeter plugins and scripts aren't supported; SVG icons aren't supported
- Arctolite Player has no volume normalizing (night mode is an equalizer curve); Arctolite Mail has no Windows notifications for new mail and reopens drafts as plain text; Arctolite Calendar usually can't read Windows' own calendars (use ICS subscriptions); Clock alarms don't wake a sleeping PC. Each app's README lists its own


## [1.21.0] - 2026-12-03

### ✨ Added
- **Plate glass** slider for the Glass plate icon shape: from full glass down to none (just the icons)
- **Page dot opacity** slider (0–100%)
- Dock hover **Grow**: the icon under the pointer gets a little bigger, the same as Home's icons (the new default; Magnify and Lift are still there)

### 🔄 Changed
- **Squircle Glass at 0 means no glass at all:** no frost, see-through colour, sheen or rim, just solid icons
- Page dots are **smaller and quieter** by default

### 🐛 Fixed
- The glass behind squircle icons no longer flashes stronger for a moment after swiping to another page (it now follows the icons while they slide), and widgets no longer redraw on every page swipe

## [1.20.0] - 2026-12-03

### ✨ Added
- **Glass tint all the way to zero:** below 30% the glass behind widgets, the search bar, the dock, the window bar and the top bar buttons fades away completely (tint, blur, sheen and edge); 0% means none at all. Menus stay readable
- **Hover effects:** dock icons Magnify (like the Mac), Lift or nothing; Home icons Grow, Lift, Glow or nothing (Settings › Appearance and Dock)
- **Page dots you can style:** Glass (small hollow rings, the new default), Solid or Pill, and their size
- **Space between widgets** (Settings › Appearance › Widgets), with more room by default

### 🔄 Changed
- The **This PC** button is just its icon
- Dock magnification works even when Windows' animations are turned off

## [1.19.0] - 2026-12-03

### ✨ Added
- **Surface opacity** for the flat look (Settings › Appearance): make widgets, the search bar, the dock, the window bar and the top bar buttons see-through, down to no background at all (menus and Settings stay solid)

### 🐛 Fixed
- With widgets on one side only, the apps **no longer shift over**: they stay centred under the search bar, and the empty side gets **extra columns** (more apps per page, on top of the columns you set). The page dots stay centred
- Store apps whose logo has lots of empty room around it (iCloud Passwords, Realtek Audio Console…) are trimmed and enlarged like other small icons

## [1.18.0] - 2026-12-03

### ✨ Added
- **Flat (no glass)** (Settings › Appearance): a clean, solid look like Material design. Widgets, the search bar, the dock, the window bar, menus, Glass Center and buttons become solid surfaces with a hint of your accent color: no see-through glass, glass edges or sheen
- **Keep space on both sides** (Settings › Appearance › Widgets): off by default

### 🔄 Changed
- **Apps use the space of a side without widgets.** If only the left side has widgets, the icons spread into the right side instead of leaving it empty (turn on *Keep space on both sides* to keep the apps exactly centred)

## [1.17.0] - 2026-12-03

### ✨ Added
- **Symbol size for every icon shape** (Settings › Icons): make Native, glass plate and rounded icons bigger or smaller in their space, like the squircle's symbol size
- **Sharper icons** (Settings › Icons, on by default): small, blurry icons are trimmed and enlarged with a bicubic resampler and sharpening, and Store apps use the big logo from their own package (crisp, and without Windows' accent square)

## [1.16.0] - 2026-12-03

### ✨ Added
- **Window buttons** in Glass Browser, Glass Photos and Glass Player: small full screen, minimize, maximize / restore and close buttons. Drag an empty part of the top bar to move the window; double-click it to maximize or restore
- **Double-tap for full screen:** a picture in Glass Photos (when it isn't zoomed in) and the video in Glass Player
- **Glass Browser: hide an extension's button** without uninstalling it (right-click or touch and hold the button › Hide its button); uninstalling now asks first

### 🔄 Changed
- **Glass Browser's Tabs button** sits next to Forward, left of the address bar, and shows how many tabs are open
- **Store app icons lose Windows' accent square in every shape but Squircle**, now matching all the shades Windows uses (Microsoft Store, iCloud, Get Started, Game Bar…)
- **Glass app icons are see-through glass** with a white symbol and a dark and a bright rim, so they show on light, dark and colorful backgrounds (LaunchGlass, Glass Files, Glass Player, Glass Photos, Glass Browser)

## [1.15.0] - 2026-12-03

### ✨ Added
- **Glass Browser on Home and in the dock**, added once automatically (remove it and it stays removed)
- **Glass Browser: extension buttons in the bar** with each extension's own icon (AdGuard, Dark Reader, Enhancer for YouTube…): tap one for its panel and per-site switches
- **Glass Browser: a hollow star** in the address bar to add a site to your favorites (filled when it's there), and a **touch keyboard button** for the address bar or any box on the page
- **Glass Browser looks:** Dark, Light, OLED black or Glass for the bar
- **Glass Browser home page** (Google to start; or this page, or any address) and **what new tabs show** (your favorites, the home page, or an address of your own)
- **Glass Browser fades scroll bars** five seconds after you stop scrolling
- **Remove Windows' color behind Store apps** (Settings › Icons, on by default): icons like Microsoft Store lose the square of accent color Windows draws behind them, in every icon shape

### 🔄 Changed
- **Glass Browser's bar is at the top** (one row, like Safari on the iPad); scrolling down still shrinks it to a small address pill, and only a quick flick up brings it back
- The **calendar widget is gray** by default instead of red

## [1.14.0] - 2026-12-03

### ✨ Added
- **Glass Browser**: the web like Safari on the iPhone, on Edge's engine. The bars sit at the bottom and tuck away to a small address pill as you scroll down (only a quick flick up brings them back); full screen covers the taskbar; tabs as a grid of pictures with swipe up to close; private tabs; bookmarks, history and a start page. **Chrome and Edge extensions** (one tap for AdGuard, Dark Reader, Enhancer for YouTube, Tampermonkey, uBlock Origin Lite, or any store link or file), a **built-in ad and tracker blocker** (EasyList, EasyPrivacy, Peter Lowe; skips YouTube video ads) and **user scripts** like Tampermonkey. Built in (`--browser`, tray and taskbar menus) and its own app: **GlassBrowser-x64.exe / GlassBrowser-ARM64.exe**

## [1.13.0] - 2026-12-03

### ✨ Added
- **Glass Home**: LaunchGlass on its own, without Glass Files, Glass Player and Glass Photos (folders, pictures, videos and music open in Windows' own apps). Its own exe (**GlassHome-x64.exe / GlassHome-ARM64.exe**), settings and install, so it can sit beside LaunchGlass
- **OLED black** background: pure black with black glass, so an OLED screen's pixels stay off (Settings › Background)
- **Invert text color**: dark text on light glass for very light wallpapers (or the other way round): the time, widgets, app names, everything (Settings › Appearance)
- **Resize the window bar** by dragging the handle on its inner edge

### 🔄 Changed
- **Now Playing** has no color: glass, the buttons and the album art. The art sits on the side with the title and previous / play-pause / next beside it. With nothing playing there's no pane at all, just the three buttons (Glass Center too)
- **Glass Files**: Copy and Delete look like the other buttons (no blue or red)
- **Glass Player**: play/pause and repeat are plain glass; your color stays on the seek bar and now the volume slider too

## [1.12.0] - 2026-12-03

### ✨ Added
- **Edit mode like the iPhone, for everything**: touch and hold an empty part of Home (or the top bar, or pick *Edit Home Screen* on a widget) and the top bar items and widgets jiggle with a − badge. Drag the time, Files, volume, brightness, Glass Center, search, status, windows, add, settings, power and close buttons to a new place or the other side; drag widgets up, down or to the other side; tap − to remove. **Top bar** and **Widget** buttons in the edit bar add things back
- **Window bar position**: bottom, top, left or right side (or off), in Settings › Layout and on the first screen
- **First setup** choices: no widgets at all, no time and date, and where the window bar goes (or none)
- **Widget spacing**: space above and below the left and right widget columns (more room under the clock by default)
- **Sticky note colors**: White, and Black with white text
- **Glass Player in Now Playing**: what it plays shows in the Now Playing widget, Glass Center, the Windows volume flyout and the lock screen, with play/pause/next/previous (and media keys) working
- **Open with**: right-click a picture in File Explorer › Open with › Glass Photos; videos and songs › Glass Player (your defaults stay as they are)
- **Glass Photos**: animated WebP pictures play, and a big glass × at the top right closes the app straight from a picture
- **Glass Files looks**: Dark, OLED black, Light or Glass (More › Appearance, or Settings › Glass Files)

### 🔄 Changed
- **Dock icons match Home**: glass plate, frosted squircle or rounded, whatever icon style you chose
- **Now Playing with nothing playing** is clean like iOS: empty glass and rewind / play / next, no placeholder cover or text (play resumes whatever played last)
- Glass Files menus (Rename, Move to, Copy path…) are solid instead of see-through, so they're easy to read

## [1.11.0] - 2026-12-03

### ✨ Added
- **Glass Photos**: your pictures like iOS Photos. Library (every photo, newest at the bottom, pinch for bigger or smaller thumbnails), Albums (Favorites, Videos, Screenshots, each folder), and a viewer with pinch-to-zoom, swipe, favorites, info, rotate, delete, slideshow, save as and set as wallpaper. Built in (pictures opened in Glass Files show in it, `--photos`) and its own app: **GlassPhotos-x64.exe / GlassPhotos-ARM64.exe**

### 🔄 Changed
- Widgets are smaller and sit on **both sides**, with the apps exactly in the middle (Now Playing and the sticky note moved to the right)
- Search and the shortcuts moved next to the clock, and the search bar shrinks to fit, so Wi-Fi, Bluetooth and battery are never cut off

### 🐛 Fixed
- **No sound in Glass Player**: the hidden preview player was muting the app's whole sound session
- Names were still cut off ("Get start…") when many rows were set: they now keep two lines in slightly smaller text
- Glass Files no longer announces whatever was on the clipboard before it opened ("1 item copied")

## [1.10.0] - 2026-12-03

### ✨ Added
- **Touch color picker** everywhere colors are chosen: a big saturation/brightness square, a thick hue bar, large swatches and a hex box
- **Fill empty spaces** and **Reset layout** in Settings › Layout
- **Glass Player settings** (gear button): seek bar and button color, hide the controls after 3 / 5 / 10 s or never, skip length, picture size, repeat, seek previews, pick up where you stopped, start in full screen
- **Make Glass Player the default** for every video and music type (in the player's settings and LaunchGlass Settings), and many more audio formats (DSD, tracker modules, TAK, WavPack, AMR and more)

### 🔄 Changed
- Changing rows or columns now refills every page in order: no more near-empty pages after making the grid smaller then bigger
- Widgets reach down beside the dock instead of being cut off above it; the dock stays between them
- The calendar's weeks fill the widget (no empty band at the bottom)
- Glass Player's controls fade after 5 seconds and stay hidden when a video repeats or the next one starts; the volume button mutes and unmutes

## [1.9.0] - 2026-12-03

### ✨ Added
- **Glass Player**: a super simple, touch-first video and music player that plays everything VLC plays (libVLC built in: HEVC, AV1, MKV, DTS, subtitles…)
  - Huge play/pause, skip and next buttons; a **seek preview picture** while you drag the seek bar
  - **Repeat this video** by default, or the **whole folder**; next/previous through the folder
  - Subtitles (automatic, embedded or any file), **picture in picture**, volume, speed, audio tracks
  - **Pinch to zoom** to fill the screen with no black bars; Fit / Fill / Stretch / 16:9 / 4:3 / 21:9 / 1:1
  - Built into LaunchGlass (Glass Files plays videos and songs in it; taskbar menu, tray, `--player`) and its own app: **GlassPlayer-x64.exe / GlassPlayer-ARM64.exe**

## [1.8.0] - 2026-12-03

### ✨ Added
- **Accent color** right at the top of Appearance, under Liquid glass
- **Squircle fill: Clear glass** — no color tint, just frosted glass behind every icon
- **Symbol size**: how big each app's own symbol is inside its squircle
- **Names wrap onto up to three lines** and use the space between icons, so long names show in full
- **System tray button** at the right end of the window bar: shows Windows' notification-area icons
- The **X now quits LaunchGlass completely** (also Close on its taskbar button). Prefer it tucked away? Settings › General › Behavior

### 🔄 Changed
- The calendar changes month only with its ‹ › buttons (no accidental swipes or scrolls)
- **Glass Files** opens full screen, and Windows' own minimize/maximize/close buttons no longer show behind Glass Files' buttons

### 🐛 Fixed
- With more rows, icons no longer slide up under the search bar: the grid shrinks to fit instead

## [1.7.0] - 2026-12-03

### ✨ Added
- **Widgets, iOS style:** small, medium or large; on the **left or right** of Home; on **every page or one page**. Touch and hold (or right-click) a widget to resize, move, reorder or remove it
- **New widgets:** Sticky Note, Now Playing (artwork, play/pause, next, previous, stop for Spotify, YouTube and more), Clock, World Clock, Calculator, CPU & Memory, Battery, Photos, Tile Puzzle and Timer. Calendar, Weather, Sticky Note and Now Playing are on by default
- **Calendar color** of your choice (red by default)
- **Widget size** slider for all widgets, and a master switch to hide them
- **Stop** button in Glass Center's now playing

### 🐛 Fixed
- **Weather and city search** now try three ways of connecting, and when Windows or a security app blocks LaunchGlass ("…forbidden by its access permissions"), the widget says so and opens the firewall settings to allow it
- Ctrl+Z while typing in a note undoes the typing, not the Home layout

## [1.6.1] - 2026-12-03

### ✨ Added
- **Inter is built in**, so every PC gets the San Francisco-like iOS look without installing anything (San Francisco itself is still used first if it's installed). Glass Files uses it too. Inter is by Rasmus Andersson, under the SIL Open Font License 1.1

## [1.6.0] - 2026-12-03

### ✨ Added
- **Glass icons:** squircles are now tinted, see-through glass over a frosted (blurred) wallpaper, with a curved highlight and a bright rim. The app's symbol stays solid. Adjust it with Settings › Icons › Glass
- **Choose what goes on Home** with checkboxes, at first setup and in Settings › Application management: Start menu apps, Microsoft Store apps, desktop shortcuts and games, in any combination (none = start empty)
- **App names:** hide them, or let long names **wrap onto a second line** instead of being cut off
- A **white-to-silver gradient** on app names and the clock, like iOS
- **iOS-style fonts:** San Francisco (SF Pro) when it's installed, then Inter, then Windows' Segoe UI Variable

### 🐛 Fixed
- **Entering a city for the weather failed** with "check your connection" on some networks. Connections now fall back to IPv4 when IPv6 doesn't work, a second place search is used if the first can't be reached, and "City, State" (like *Austin, TX*) works

## [1.5.0] - 2026-12-03

### ✨ Added
- **iOS-style squircle icons**: every app icon sits in a filled squircle with no transparency
  - Icons with see-through edges are filled with the **colour that appears most in the icon**
  - Icons that are basically one colour get a lighter or darker shade of it, so they stay visible
  - Store-app icons that Windows drew on your **accent colour** lose that plate first
  - A soft liquid-glass light and rim on every icon. Switch back in Settings › Icons › Icon shape
- **Calendar widget**: a liquid-glass month on the left of Home, right under the time, with the days of the week and today circled. Swipe sideways (or scroll) for other months; tap the month to return to today
- **Weather widget** below it, iOS style: place, temperature, conditions, high and low, and the next five days
  - Tap it to choose the location: **your Wi-Fi / internet connection** (about where you are), **your location** (Windows location, precise) or **a city you enter**
  - °C or °F (automatic by region). Weather from the free Open-Meteo service

## [1.4.1] - 2026-12-03

### ✨ Added
- **Glass Files is also its own app**: `GlassFiles-x64.exe` / `GlassFiles-ARM64.exe`, a separate portable exe with its own taskbar button, icon and settings. Open a folder with `GlassFiles.exe "D:\Photos"`. It's still built into LaunchGlass too

## [1.4.0] - 2026-12-03

### ✨ Added
- **Glass Files**, a touch-first file manager
  - Big tiles or a roomy list. Tap to open; touch and hold (or tap an item's circle) to select
  - Big buttons for **Copy, Cut, Paste, Copy to…, Move to…, Rename, Delete**, plus zip/unzip, Open with, Copy path and Properties
  - **Two panes, only when you want them:** after you copy or cut, a **Side by side** button opens a second pane to drop the files into. *Copy to…* can also open it with a big “Copy 3 items here” button. With two panes: **Copy / Move to other side** in one tap
  - Drag and drop between panes, the side bar, the desktop and other apps
  - Shares the Windows clipboard with File Explorer; copy, move and delete use Windows' own progress, conflict and Recycle Bin handling
  - Search the folder as you type; press Enter to search subfolders too
  - The Explorer button and dock folders open it (switch back to File Explorer in settings). Also `--files` and the taskbar menu
- **Slide along the bottom pill** to switch apps: right for the app you used before, keep going for older ones, left to come back
- **Window previews:** drag a preview to the **left or right side** of the screen to split the screen with it (then pick what goes beside it)
- **Glass Center:** battery details (time left, charging, Battery saver), network details (Wi-Fi name and signal), **Rotation lock**, a **touch keyboard** button and a Battery saver tile

### 🔄 Changed
- Swiping a window preview up now follows your finger and a quick flick is enough to close it

## [1.3.0] - 2026-12-03

### ✨ Added
- **Edge panels** over every app, like on Samsung tablets
  - **Top:** a glass tab for **Glass Center**. Swipe down, tap or scroll.
  - **Bottom:** a home-bar pill just above the taskbar for **open windows** with live previews. Swipe up, tap or scroll.
  - After 10 seconds they **fade out completely** and become a thin invisible strip, so you can swipe in from anywhere along the middle of the edge
- **Bottom edge scroll:** push the pointer to the bottom of the screen and scroll for the window previews
- **Top edge touch swipe:** swipe down from the top bezel over any app for Glass Center
- **Home screen:** swipe or scroll **down** for Glass Center and **up** for open windows, wherever the pointer is (configurable). Shift + scroll changes pages
- A new **sliders icon** for Glass Center

### 🔄 Changed
- Sound, brightness and Glass Center buttons moved to the **left of the search bar**, next to File Explorer
- Three-finger touchpad swipes follow the same up/down choices

## [1.2.1] - 2026-12-03

### ✨ Added
- **More ways to open Glass Center**
  - **Scroll at the top edge**: push the pointer to the top of any screen and scroll (mouse wheel or two fingers), over any app
  - The top-edge handle is now an easy **round glass button** (or a slim pill), and scrolling over it opens Glass Center too
  - A **Glass Center button** in the launcher's top bar; scrolling over the top bar also opens it
  - **Glass Center** in the tray icon menu and in LaunchGlass's **taskbar right-click menu**
  - A **Glass Center shortcut** for the desktop and Start menu that you can pin to the taskbar as its own one-click button

### 🐛 Fixed
- Opening Glass Center from the launcher no longer tucks the launcher away

## [1.2.0] - 2026-12-03

### ✨ Added
- **Glass Center**: pull down from the top edge over **any app** for a real acrylic-glass control center
  - Brightness for the built-in screen and DDC/CI monitors
  - Volume, mute and **sound output switching** (speakers, headphones, Bluetooth)
  - **Wi-Fi**, **Bluetooth** and **airplane mode** toggles; Night light and Focus shortcuts
  - **Now playing** card with artwork and play/pause/skip (Netflix, Spotify, YouTube…)
  - Quick actions: screenshot, window switcher, lock, settings
  - Opens with the top-edge handle, `Ctrl+Alt+C`, or the launcher's status button; steps its handle aside for exclusive full-screen games

## [1.1.0] - 2026-12-03

### ✨ Added
- **Liquid glass** material: blurred, color-boosted, lens-magnified wallpaper behind every panel, with specular rims and sheen
- **Dock** (macOS style) with magnification, launch bounce, running dots, sideways scrolling, **folder stacks** and an optional **recent apps** section
- **Window bar**: a large touch-friendly taskbar inside the launcher, with optional **grouping**
- **Snap layouts by touch** (halves, thirds, quarters, full screen) with **snap assist**
- **Window switcher** with live previews (`Ctrl+Alt+W`, three fingers up)
- **Smart folders**: Recently added, Recently used, Most used, Favorites and categories
- **Recent files and quick actions** in app menus
- **Drag and drop** files onto dock apps, stacks, the dock, Home and the Explorer button
- **Top bar controls**: File Explorer button (any location), **sound** panel with output-device switching, **brightness** for built-in and DDC/CI monitors
- **Quick customize** sheet and a *Dock and window bar* settings page
- **Home modes**: all apps or start empty; easy **Add apps** grid
- Precision **touchpad** gestures (two-finger pages, three-finger swipes, pinch)
- **Taskbar and Start menu** pinning prompt and guide; LaunchGlass **stays on the taskbar**
- **Update by opening a newer exe**: no uninstall, settings kept
- Easy **uninstall** from Settings

### 🐛 Fixed
- The launcher no longer hides when the screen dims or locks
- Search could open by itself after closing Settings and hide the icons

## [1.0.0] - 2026-12-02

- First release: full-screen touch launcher with pages, folders, edit mode, search, wallpapers, gestures, settings, backups and a per-user installer.
