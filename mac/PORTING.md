# Moving an Arctolite app from Windows to the Mac

Arctolite for Mac is one separate Apple Silicon app per Windows app. Done: all 23 (1.2.0: level with the usual alternatives, compared twice). The Launcher, Edges and Messages are left out on purpose (the owner decided, 31 Dec 2026). **Read `Apps/Almanac` and `Shots/Almanac` first and do the same; look into the others when you need something they already solved** (sound out: Music; VLC: Player and Music; notifications, Keychain: Bible; Swift library, microphone, speech, global shortcut, menu bar mode, links between apps: AI; Objective-C library: Player; file watching, thumbnails: Photos).
Goal: the Mac app has what the Windows app has. Same look, same words, same features, except what only makes sense on Windows. Moving code beats rewriting it.

## How
- `src/Arctolite.Core` (logic, tested, runs on the Mac) is used as it is. Change it only when needed, never so that Windows behaves differently.
- `mac/Kit` has the Windows apps' building blocks under the same names on Avalonia 12: `Ui`, `GlassButton`, `ToggleSwitch`, `GlassSlider`, `ChoiceChips`, `GlassTextBox`, `Kit`, `VirtualGrid`, `Images`, `TimeKit`, `Anim`, `AppWindow`, `AppPalette`, `SheetHost`, `ToastHost`, `Skin` (Windows' `Theme`), `Log`, `AppHost`, `SharedFile`, `Pick` (file windows), `Mac` (Apple's symbols, OCR, voices, thumbnails, Trash, open/reveal, notifications). `Wpf.cs` gives WPF names (`Visibility`, `ActualWidth`, `FontWeights`, `ToolTip`…).
- `python3 port.py <windows.cs> <mac.cs>` copies a file and does the routine renames. Fix the rest by hand. Mouse/touch events become pointer events (`x.OnClick(…)`, `x.OnRightClick(…)`, `Kit.Pressable`). Touch gestures stay (see "Touchscreen Macs"). Windows sources: `src/ArctoliteLaunch/UI/…` and `…/Services`.
- Add what's missing to the Kit when more than one app could use it, else to your app. Keep Kit changes small and additive (others are working too): never rename or change what's there.
- Icons: `Symbols.Map` turns Windows' glyph codes into SF Symbols; `"sf:name"` works anywhere a glyph does. Check that each icon means the right thing.
- Made for a mouse, trackpad, keyboard and fingers: click, right-click menus, scroll, hover, ⌘ shortcuts (⌘, settings, ⌘F search, ⌘O open…). Say "click", "Mac", "Finder", "Trash", "macOS"; "click" also stands for a tap; never "PC", "Windows", "Explorer", "Recycle Bin".
- Settings: `SettingsSheet(…)` from the ⋯ menu and `MacApp.Settings`. It already has the look, accent, glow and the credit "created by burnSYMBOL.com".

## Web pages: `WebPane` (in place of WebView2)
Apple's WebKit in a control: `Kit/WebPane.cs` (read its comments), `Kit/Native/ArctoliteWeb.m`, every feature in use in `Shots/Web`. Checked in a real window too: the page lies under the window, menus and sheets go over it and get their clicks.
- App: `after() { Kit/Native/build.sh "$1/Frameworks"; }` in bundle.sh, `TransparencyLevelHint = [WindowTransparencyLevel.Transparent]` on the window. Checks: the `WebLibrary` target and `WebPane.Library = …` as in `Shots/Web`; `Drive.Pump` lets WebKit work, `await pane.Draw()` puts the page into the picture.
- `LikeWebView2()` gives pages `chrome.webview`; an app's own pages are `arctolite://…` (`WebPane.Pages`) in place of virtual hosts. Messages can come from any site: check the origin. Missing something? Add it to the Kit, small and additive, with a check.
- A pane costs a process: make it when it's needed, `Close()` it when it isn't. Nothing online in checks but a small server on 127.0.0.1.

## Touchscreen Macs
There are MacBooks with an OLED touchscreen now (macOS 27), and these apps come from a touch-first suite: keep that. macOS turns a finger's tap into a click; the Kit (lead's work, `Kit/Touch.cs`) turns finger scrolling into wheel events, pinching into the trackpad's magnify event and holding into a right click. So in the apps:
- Anything to click is at least 36 points in both directions, or has invisible room around it; neighbours don't overlap.
- Nothing is reachable only by hovering or only by a right click or key: a ⋯ button, a selected state or holding does it too.
- Keep Windows' swipes and drags (swipe a row, drag to reorder, swipe between pages) where they come over at little cost; they work with the mouse as well. Things that are dragged or drawn on (sliders, canvases, crop handles) set `Touch.SetDrags(control, true)`, so that a finger drags instead of scrolling (sliders do it by themselves).
- The look "OLED black" is really black (#000) for the window and large areas; no large, bright, never-changing parts there.
- Built for macOS 13 and newer all the same; nothing depends on touch.

- Nothing that may answer on another thread is started in Main before `MacApp.Run` (Clock, Reminders and Calendar died at their first real start that way: the answer touched `Dispatcher.UIThread` first). Use `MacApp.Ready`.

## Rules
- **Idle means idle.** Nothing polls, animates or wakes up while nothing happens or nobody can see the window. No timers running "just in case"; stop them when paused, hidden or done.
- Private: no account, nothing sent anywhere except what the feature itself needs (a feed, a search). Anything that goes online by itself on Windows and is optional is opt-in here. Never log what the user typed, read or searched.
- Files are only ever moved to the Trash, after a clear action (`Mac.Trash`). Never overwrite a user's file without asking.
- No blocking work on the UI thread. No email address, user name or absolute home path in any file.
- Don't add packages without need; no paid services, no Electron/Node/Docker. Don't download anything beyond NuGet packages.
- Keep code tidy and commented like the source it comes from. British or American spelling: as the Windows app has it.

## Checking (everything off-screen; never open windows on the user's Mac)
- `Shots/<App>/{Shots.csproj,Checks.cs}`: drives the real window with real clicks and keys through `Drive`, checks what matters, and takes pictures. `OUT=<folder> ./check.sh <app>`. Keep one run under about a minute; use several parts that run side by side if it needs longer.
- **Look at the pictures yourself** (Read the PNGs), light and dark, a small window (about 700×520) too. Fix cut-off text, wrong icons, missing pictures, low contrast.
- Check behaviour, not only looks: data survives a restart, errors are said kindly, empty states, long texts, thousands of items.
- `NODMG=1 ./make-app.sh <app>` must build. The packaged app is trimmed: JSON types that are only reached by reflection must still work (keep with a source-generated context or `TrimmerRootDescriptor`/`DynamicDependency`), so run the packaged program once off-screen if you can. Don't start it with a window: the lead does live tests.
- `Apps/<App>/bundle.sh` sets the App Store category, the file types it opens and extra files (`after()`).
- The Windows project's tests must still pass if you touched Core: `dotnet test tests/Arctolite.Tests` from the repository root.
- Commit on your branch (`git commit`, trailer `Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`), nothing else. Don't push.

## What the first live tests taught (1.0.0)
- The off-screen checks skip everything behind `!MacApp.Headless`, so that code has never run when you are done. The Player crashed at its first real start there: its own library was called before anything had said where it is. Register library paths in a `[ModuleInitializer]`, load what a library leans on first, and list in your report every line that only runs in a real window. Give native code a no-window self-check in the packaged app (like the Player's `--check`) and run it.
- A blinking text cursor, a hidden animation or a running timer keeps the screen's clock awake (6% of a core). The Kit rests the cursor; look for the rest.
- macOS asks before an app reads Music, Desktop, Documents, Downloads, the camera, the microphone… and the call waits meanwhile. Never on the UI thread; say on screen what is being waited for ("If macOS asks, click Allow"); handle "no" kindly; put the reason in Info.plist (`EXTRA` in bundle.sh).
- Tests never touch the user's own files, accounts, calendars, camera, microphone or speakers. Get the user's folders only through `Storage.UserFolder("Documents")`: with throw-away settings (`ARCTOLITE_HOME`) it is always a stand-in.
- Passwords and keys go in the Keychain, never in a file, never in a log. Checks use a stand-in for it.

## Player: smoothness, measured live (31 Dec 2026)
With Low Power Mode on, a 60-frames film sometimes shows only about 38 pictures a second for a whole run. It isn't ours: Apple's own AVPlayer did the same with the same film (2 of 5 runs, counted from screen recordings). Steadier time stamps, lining frames up with the refreshes, longer head starts (60–150 ms), frame durations and a display link kept running were all tried and made no difference. Test with the window uncovered (`ARCTOLITE_ONTOP=1`): macOS doesn't draw covered windows.

## Look at every see-through window live, once
Off-screen checks never use the layers under a window (camera, web pages, video), so they can't notice something solid painted over them: Camera's picture was black that way while 40 checks passed. `LIVE_ENV="ARCTOLITE_CAMERA_PICTURE=<picture>" ./live.sh camera …` shows a picture in the camera's own layer without turning the camera on. After a test, `lsappinfo front` may still name a closed app: hand focus to Finder, not to that.

## What 1.2.0's live tests taught
- **Start every packaged app for real before it goes out** (`./start-all.sh`): once with empty settings, once with settings in use. Clock ended itself at every start without a timer while all its checks passed: a window that hasn't come up yet counted as "hidden" (`Linger.Hidden`).
- The menu bar item (`StatusItem`) is macOS' own NSStatusItem: Avalonia's TrayIcon throws when its menu is replaced and is too narrow for words.
- AVFoundation: everything that changes a capture session happens on one queue, making its preview layer too, or `startRunning` ends the app now and then.
- macOS shows an app's menus only once its window is in front. `open -n <app> <file>` without `-a` starts a second Finder for a folder; use `open -n -a <app> <file>`. A file given with `--args` is opened twice.
- A test that opens an app again must pass `ARCTOLITE_HOME` again, or it runs with the user's real settings.
