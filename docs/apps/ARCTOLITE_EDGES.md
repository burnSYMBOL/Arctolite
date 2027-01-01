<div align="center">

<img src="../../assets/apps/png/ArctoliteEdges.png" alt="Arctolite Edges icon" width="128">

# Arctolite Edges

**Edge handles, drawn gestures, a floating Assist button and the Orbit radial menu — plus an on-screen keyboard, dictation, handwriting and screen recording — over every app, made for touch.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Edges**, built into Arctolite, puts shortcuts on the edges of your screen. Thin, see-through **edge handles** sit just inside the screen edge: swipe in, swipe in and hold, slide along one, tap, double-tap, hold it, or swipe with two fingers — each runs the action you choose (open an app, show the keyboard, go back, take a screenshot, turn the volume up…). Start on a handle and **draw a letter or shape** (C for Calendar, M for Maps, a circle for Orbit, a zigzag for a screenshot). **Assist** is a floating glass button like AssistiveTouch, and **Orbit** is a radial menu that blooms around your fingertip. None of it ever takes the keyboard away from the app you're typing in. Edges also brings five things Windows does its own way: an iPad-style **on-screen keyboard**, **voice dictation**, a 🎤 / ✍ **helper beside the text field you're in**, a **handwriting** pad and **screen recording**.

---

## ✨ Features

### 📏 Edge handles
- As many handles as you like (up to 16), on any edge: **left, right, top or bottom**, several per edge
- Each one: **position** and **length** along the edge, **bar thickness**, **touch width**, **gap from the edge**, **colour** and **opacity**, which **display** (main, every display, or one in particular)
- 🆕 **Interaction opacity** (3.16.1, 15 % by default, also for older settings): while you touch a handle its bar fades in to this opacity, stays during the gesture and fades back to its resting opacity about 400 ms after you let go (instantly with *Reduce motion*), so an invisible handle shows where it is while you use it. Dragging its slider previews it on the handle
- 🆕 **Look changes apply live** (3.16.1): opacity, thickness, colour, length, touch width, position and gap show on the running handle as the slider moves
- Gestures on a handle, each mapped to any action: **swipe in**, **swipe in and hold**, **long swipe in**, **slide up / down along it** (left / right on top and bottom handles), **tap**, **double-tap**, **touch and hold**, **two-finger swipe**, and **draw a gesture**
- A **live label while you swipe** ("→ Keyboard") and a trail under your finger; slide back to the edge to cancel
- Works with **touch, pen and mouse**
- Never steals focus: shortcuts like **Back** or **Show desktop** go to the app you were using
- **Works everywhere** (3.16; over the home screen fixed in 3.16.1 — the home screen's constant layout updates and the once-a-second re-raise made Windows and WPF send "mouse moves" at a resting cursor, which turned the touch-only handles click-through, so touches fell through to the home screen): over every app, Arctolite's home and its full-screen apps. Hides only while the PC is locked and, if you ask for it, while the launcher is open or (per handle) while a game runs in exclusive full screen
- 🆕 **3.16 defaults** (applied once to older settings too; anything you change afterwards stays): every handle is **invisible** (0 % opacity — it still works), runs the **full length** of its edge with an 8.5 px bar and a 27 px touch area
  - **Right edge:** swipe in → Arctolite; swipe in and hold → Windows Start; long swipe in → Arctolite's Task view; **slide up / down → volume**, continuously (one slide goes all the way from 0 to 100 % with a live meter); touch and hold → Orbit
  - **Left edge:** tap → AI island; **slide up / down → brightness**, continuously; touch and hold → Orbit (swipe in → Back, swipe in and hold → previous app, long swipe → Task View)
  - **Top edge:** swipe down → Arctolite Center. **Bottom edge** (at the very bottom of the screen, over the taskbar, so a swipe up from the edge starts on it): swipe up → Arctolite's Task view. Both are **touch and pen only**: the mouse goes straight through to the app underneath (the band turns click-through on the first mouse move over it and takes touches again once the pointer leaves or rests), and a tap is passed on to the app (or the taskbar) as a click, a touch and hold as a right click. They replace the launcher's visible Arctolite Center tab and open-windows pill while Edges runs
- **Slide along for volume or brightness** (per handle): the level follows your finger — where it came down is the starting level, the end of the edge you slide towards is 100 % (or 0 %), and sliding back returns to where you started
- **Multi-monitor and per-monitor DPI aware**: handles stay put when displays, scaling or the taskbar change
- A **mini screen** in the settings: drag a handle along its edge, or onto another edge
- 🆕 **Set them up in Arctolite's intro** (3.1): its *Edges* page switches handles on or off and sets each handle's gestures to any action, and the launcher's own handle

### ✍️ Gestures
- Built-in shapes: **C, M, W, Z, S, circle, zigzag, tick, ^, V, L, &gt;, &lt;, triangle and X** (two strokes)
- **Off by default** (3.16, switched off once for older settings too). Off also switches off drawing from the edge handles; their swipes, slides, taps and holds keep working
- Start on a handle and draw, or open the **gesture pad** (the *Gesture pad* action) and draw anywhere, with several strokes if you like
- **Record your own**: draw it three times, name it, pick its action
- **Try it** area in the settings shows what each drawing is recognised as
- A strictness slider; scribbles and unclear drawings are ignored rather than guessed

### 🔘 Assist
- **Off until you switch it on** (*Edges › Assist*, which the **A-Assist** tile in Arctolite's Utilities folder and `Arctolite.exe --assist` open; there you also choose what's on each page of its menu, reorder, add or remove pages, or go back to the default menu); 2.5 switched it off once for older settings too
- A floating glass button that **snaps to the side** you drop it near and **fades to 35 %** when idle
- 🆕 **Edges › Assist** (3.1): a master switch, and an editor for the menu's **pages**: add, remove and reorder actions, move one to another page, add, remove or reorder pages, or reset. Changes apply live
- **Tap** for a glass menu of up to nine actions per page (more pages behind "More"); **touch and hold** for Orbit
- **Turn the menu's pages** with a one- or two-finger swipe, a two-finger scroll on the touchpad (up / down or sideways) or the mouse wheel, with page dots and a slide
- **Remembers its spot on each display**; moves aside when the text cursor of the app you're typing in would be under it (classic apps; browsers don't report their cursor)
- Hides in full-screen apps (optional)
- **Stays above the Arctolite launcher:** it isn't hidden by *Hide handles while Arctolite is open* or by the full-screen check, and is raised whenever the launcher comes forward

### 🪐 Orbit
- A radial menu **centred on your fingertip** with 2–8 slices and an optional **second ring** per slice
- Touch and hold a handle or the Assist button, **slide toward a slice and let go**; or press **Ctrl+Alt+O** (changeable) and tap
- **Turns to the free side near edges and corners** (a half ring at an edge, a quarter ring in a corner) so nothing ends up off-screen
- Names on the slices, a "pop" when your finger lands on one
- 🆕 3.16 ring: Start, Task View, keyboard, **Task Manager**, **Arctolite Task view**, **Ctrl+Alt+Delete**, desktop, Arctolite (they replace screenshot, play / pause and Arctolite Center on rings still set to the old default)

### ⚙️ Actions
- **Windows:** Start, Task View, show desktop, quick settings, notifications, search, back, previous app, minimise / maximise / close the active window, Windows Settings, **Task Manager**, **Ctrl+Alt+Delete** — Windows keeps the real one to itself (it's sent only where the *SoftwareSASGeneration* policy and UI access allow), so otherwise Arctolite shows its own **security options**: Lock, Switch user, Sign out (asks first), Change a password, Task Manager
- **Capture:** screenshot (snip)
- **System:** lock, sleep (asks first), brightness up / down (built-in screens), Arctolite Center, the Arctolite launcher, **Arctolite's Task view** (its window switcher), Orbit, the gesture pad, the Assist menu
- **Media:** volume up / down, mute, play / pause, next, previous
- **Every Arctolite app**, plus what other features add — the on-screen keyboard, dictation, handwriting and screen recording show up in every picker automatically
- A **big searchable action picker** with icons

### ⌨️ On-screen keyboard
- An iPad-style **keyboard** that types into whatever app has focus, and **never takes focus** from it
- **Layouts** for your Windows input language (QWERTY, AZERTY, QWERTZ, Spanish, Nordic, Danish / Norwegian, Russian; the layout key cycles your installed languages), **numbers**, **symbols**, a **number pad** and a searchable **emoji** page with recents
- Tap **⇧** for one capital, double-tap for caps lock; **hold a key** for its accents and slide to one; **swipe down on a key** for the small character drawn on it (q → 1, a → @…); **drag on the space bar** to move the cursor (with ⇧ to select); **Ctrl, Alt and ⊞** are sticky like Shift
- Two quick spaces type ". " and sentences start with a capital (both only for what you type on the keyboard; each can be turned off)
- A **clipboard row** of recent copies above the keys: tap one to paste. Kept in memory only; copies marked private by password managers are skipped
- **Docked**, **floating** (drag the top bar, resize from the corner) or **split** into two halves at the screen edges
- **Several fingers at once**, pen and mouse
- **Shows by itself** when a text field gets focus (on by default on PCs with a touchscreen) and hides when you leave text fields or type on a hardware keyboard. *Use instead of the Windows touch keyboard* turns Windows' own automatic keyboard off and puts it back when you turn this off again
- Shortcuts like Ctrl+Z go to the right key in the app's own keyboard layout, so they work on AZERTY too

### 🎤 Voice dictation
- A floating **mic pill**: what you say appears live in the pill and each finished phrase is typed into the field you're in
- Stops after a few seconds of quiet (4 by default), when you tap it, or when you say *"stop listening"*
- **Voice commands:** *comma*, *period* / *full stop*, *question mark*, *exclamation mark*, *colon*, *semicolon*, *new line*, *new paragraph*, *open / close quote*, *open / close paren*, *dash*, *hyphen*, *ellipsis*, *delete that* / *scratch that*, *backspace*, *press enter*, *press tab*; *literal comma* types the word. Spaces and capitals carry on correctly across phrases
- Listens with **Arctolite AI's speech engines**: **Vosk**, offline, on x64 PCs (a one-time download of the same English model Arctolite AI uses), or **Windows speech recognition** (on ARM64, or if you choose it)
- Never types into password boxes

### 💬 Text-field helper
- A small chip with **🎤** (dictate) and **✍** (handwrite) beside the text field you're in, in any app or web page (YouTube's search box in Edge, Chrome or Arctolite Browser included)
- Shows once focus rests on a field, moves along when you go to another field, and stays put instead of flickering; it sits right of the field, inside a wide field's right end, or above or below it, always on screen
- Hides while you type on a hardware keyboard, until you move to another field
- **On by default on PCs with a touchscreen**, off otherwise: one switch in Edges' settings. Password fields are left alone unless you turn them on

### ✍ Handwriting
- A writing pad for **pen, finger or mouse**, read by **Windows' own offline handwriting recognition** (the handwriting languages installed in Windows)
- **Suggestions** above the pad; the best one is typed after a short pause (1.1 s by default) or when you tap it, with a space after each word
- **Gestures:** scratch out written words to erase them (on an empty pad: delete the last word typed); a line to the right is a **space**, to the left a **backspace** (on an empty pad or right of the ink; a line through letters stays ink); **↵** (down, then left) is **Enter**

### ⏺ Screen recording
- Record the **whole screen**, a **window** or a **region**, with **system sound** and / or your **microphone**, to an **MP4** (H.264 video, AAC sound) in `Videos\Captures` (or a folder you choose), named like the Snipping Tool's: `Screen Recording 2026-12-05 at 14.03.22.mp4`
- **Start:** `Ctrl+Alt+R`, the **Record** button in Arctolite Center, or any edge action. A bar asks **Screen / Window / Region** with sound and mic switches; for a window or region, the screens dim and you tap the window or drag the region. Then a **3-2-1 countdown** (adjustable)
- **While recording:** a small floating control with a red dot and the time, **pause / resume**, **mic mute** and **stop** (drag it anywhere); an optional red outline around a region; Windows' yellow capture border (optional on Windows 11; Windows 10 always shows it). None of these end up in the video
- **When it ends:** a notification with **Open**, **Show in folder** and **Share**. Closing the recorded window stops and saves
- **30 or 60 fps**; screens larger than 4K are scaled down to 3840 × 2160
- **Arctolite Center's capture button** (*Arctolite Center settings › Capture button*, also on the recording page): **Automatic** (Screenshot and Record side by side when they fit, as they do at Center's usual width; otherwise Screenshot, with press and hold to record), **Screenshot**, **Screen recording** or **Both**. While recording, the Record button shows a red dot and the time; tap it to stop

### 🧩 More in the same window
- The **keyboard, dictation, text-field helper, handwriting** and **screen recording** settings pages live in Arctolite Edges too
- **Import / export** all settings as one JSON file; looks: **Light**, **Dark** or **OLED black**. Until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)


### 🆕 New in Arctolite 3.1
- **Assist settings**: the A-Assist tile opens *Edges › Assist*, with on/off and an editor for each page of its menu
- **Edge handles in the intro**: Arctolite's intro sets handles and each one's gestures
- Edge panels and Assist stay above Arctolite's full-screen apps

### New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, runs the handles, gestures, Assist and Orbit (open the settings with `Arctolite.exe --edges`). There's no separate download any more; your settings carry over
- **Looks:** Light, Dark or OLED black, matching Windows' light or dark setting until you pick one (Frosted and Gray are gone; bars, menus, sheets and the input windows are solid)
- Per-app version numbers are retired: Edges shares Arctolite's version

### New in Arctolite 2.5
- **Assist is off** until you switch it on, its menu **pages** with swipes and two-finger scrolling, and it **stays above the launcher** (see *Assist*)
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+Alt+O` | Orbit at the mouse pointer (change it or turn it off in Orbit's settings; `Ctrl+Alt+Space` is the launcher's) |
| `Ctrl+Alt+R` | Start a screen recording (asks what to record) or stop the current one (changeable on the recording page) |

Every action, including *Show keyboard*, *Dictation*, *Handwriting*, *Text-field helper on / off*, *Record screen / window / region* and *Pause recording*, can go on a handle gesture, a drawn gesture, an Assist page or an Orbit slice.

---

## ⬇️ Open it

Arctolite Edges is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases) and open it. **No admin rights.** The handles run while Arctolite runs; open Edges' settings from its tile on Home (in the Utilities folder) or with `Arctolite.exe --edges`, and turn Assist on or off with `Arctolite.exe --assist`.

- Closing the Edges window keeps the handles running
- Settings live in `%LOCALAPPDATA%\Arctolite\Edges\settings.json`; the keyboard, dictation, helper and handwriting settings in `input.json` and the recording settings in `recording.json` beside it

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows): `./build.sh` runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`.

The code is `src/ArctoliteLaunch/UI/Apps/Edges/` (windows, Win32; the input features in `Input/`, screen recording in `Recording/`) and `src/Arctolite.Core/Apps/Edges/` (the gesture recogniser, swipe rules, handle geometry, radial layout and settings — unit-tested in `tests/Arctolite.Tests/EdgesTests.cs`), with the keyboard, dictation, text-field, handwriting and recording logic in `src/Arctolite.Core/Apps/Input/` and `src/Arctolite.Core/Apps/Recording/` (tested in `tests/Arctolite.Tests/InputRecordingTests.cs`).

---

## 🔧 How the keyboard, dictation and recording work

The edge handles, gestures, Assist and Orbit run these features through shared action keys (`SystemActions`); their settings are pages in the Edges window (`FeatureHub`).

| Action key | What it does |
|---|---|
| `keyboard.show` / `keyboard.toggle` / `keyboard.hide` | Shows, toggles or hides the keyboard |
| `dictation.toggle` | Starts or stops dictation into the focused field |
| `handwriting.show` | Opens the handwriting pad |
| `texthelper.toggle` | Turns the text-field helper on or off |
| `record.toggle` | Starts a recording (asks what to record) or stops the current one |
| `record.screen` / `record.window` / `record.region` | Starts recording that directly |
| `record.pause` | Pauses or resumes (only while recording) |

- **Never taking focus:** the keyboard and every floating input window (`NoActivateWindow`) are `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`, answer `WM_MOUSEACTIVATE` with `MA_NOACTIVATE` and `WM_POINTERACTIVATE` with `PA_NOACTIVATE`, are shown without activation, and nothing inside them is focusable. One pointer handler hit-tests the keys itself, so several fingers can type at once.
- **Typing** goes through `SendInput`, one batch per key: characters as Unicode (`KEYEVENTF_UNICODE`, both surrogate halves for emoji), so the keyboard's layout never has to match the app's; Enter, Backspace, Tab, Esc and the arrows as virtual keys with scan codes; shortcuts as the character's key in the foreground app's layout (`VkKeyScanEx`).
- **Auto-show** follows focus with UI Automation. It doesn't appear while Windows' own touch keyboard is up. *Use instead of the Windows touch keyboard* sets `EnableDesktopModeAutoInvoke` and `TouchKeyboardTapInvoke` under `HKCU\Software\Microsoft\TabletTip\1.7`, saving the old values and putting them back when it's turned off.
- **Dictation** uses Arctolite AI's listeners (`UI/Apps/AI/VoiceInput.cs`) as they are: `VoskListener` on x64 and `WindowsListener` on ARM64 or by choice. Their continuous listeners end an utterance on a pause, which is when it's typed; `DictationComposer` handles the voice commands, spacing and capitals, and continues after text already in the field when it can be read (plain edit boxes).
- **Text-field helper:** `FocusTracker` listens to UI Automation's focus-changed event on its own MTA thread (with a cache request, so a focus change costs one cross-process call); text fields are Edit, editable Document and editable ComboBox elements (`TextFieldRules`), and the field's position is read again every 400 ms while it has focus. `FieldPresence` shows the chip after focus has rested 120 ms, moves it between fields, hides it 350 ms after focus leaves text fields and ignores jitter of a few pixels; `ChipPlacement` keeps it on screen. Hardware typing is noticed with raw input (`RIDEV_INPUTSINK` on a message-only window); injected keys have no device handle, so the keyboard's own typing doesn't count.
- **Handwriting:** a WPF `InkCanvas` whose ink is copied into a WinRT `InkStrokeContainer` (`InkStrokeBuilder.CreateStrokeFromInkPoints`) and read by `InkRecognizerContainer`; the gestures are `HandwritingGestures`.
- **Recording video:** `Windows.Graphics.Capture`, with the capture item from a monitor or window handle (`IGraphicsCaptureItemInterop`) and frames as Direct3D 11 textures in a free-threaded frame pool on Arctolite's own D3D11 device. Each kept frame is copied (`CopySubresourceRegion`) into a texture of a fixed even size, which crops a region, keeps the size when a recorded window is resized and frees the pool's buffer at once, then handed over with `MediaStreamSample.CreateFromDirect3D11Surface`. Frames never leave the GPU.
- **Encoding:** a WinRT `MediaStreamSource` (BGRA8 video and 16-bit PCM sound) fed to `MediaTranscoder.PrepareMediaStreamSourceTranscodeAsync` with an MP4 profile (H.264 at a bit rate from the size, frame rate and quality; AAC 192 kbit/s), hardware acceleration on. It's all in Windows, uses the GPU's encoder when there is one (Windows' software encoder otherwise), and needs no third-party binaries such as FFmpeg.
- **Sound:** WASAPI in shared mode on its own thread, loopback on the default playback device (system sound) and the default microphone, into `AudioMixer`: converted to 48 kHz stereo, buffered (at most 300 ms, so delay can't build up) and mixed as fast as the recording's clock advances. A source with nothing to give (Windows sends no loopback sound while nothing plays) adds silence.
- **Sync:** one clock (QPC) for everything. Frames carry their capture time, sound is produced against the same clock, and `RecordingTimeline` removes paused time from both. Windows only sends a frame when something changes, so a still screen repeats the last frame every half second; `FramePacer` caps frames at the chosen rate and timestamps stay strictly increasing.
- The recording control, countdown, outline and notification are kept out of the video with `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`; one dimming overlay per monitor keeps window and region picking exact with mixed scaling. Sharing uses Windows' share sheet (`DataTransferManagerInterop`).

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- **Windows' own edge swipes.** Windows opens notifications or widgets when a finger slides in from the outermost pixels of a touchscreen. Handles sit a few pixels inside to stay clear of that. If both still react, you can turn Windows' swipes off — Arctolite Edges never does this for you:
  - *Pro / Enterprise / Education:* Local Group Policy Editor (`gpedit.msc`) › Computer Configuration › Administrative Templates › Windows Components › Edge UI › **Allow edge swipe** › Disabled
  - *Home:* in an administrator Terminal: `reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows\EdgeUI" /v AllowEdgeSwipe /t REG_DWORD /d 0 /f` (delete the value to undo)
  - Sign out and back in afterwards. Edges › Help › *How* shows these steps and can copy the command.
- **Apps running as administrator** don't accept keys from normal apps (a Windows rule), so shortcuts like Back or Show desktop can't reach them, and the keyboard, dictation and handwriting can't type into them (the keyboard says so)
- **Emoji** on the keyboard's emoji page are drawn in one colour: Windows' classic desktop apps (WPF) show emoji in outline
- **Dictation** with Windows speech recognition needs *Online speech recognition* on (Settings › Privacy & security › Speech) and sends your voice to Microsoft; Vosk (x64) stays on the PC
- **Brightness** works on built-in screens (through Windows); external monitors aren't changed
- A handle's touch area covers a thin strip of the app underneath; make it narrower or shorter in the settings if it gets in the way of a scroll bar
- **Battery:** nothing runs in a loop — Edges reacts to Windows' own notifications (display changes, full-screen apps, focus changes, locking)
- Everything stays on this PC; nothing goes online, except the one-time download of the dictation model on x64 (from github.com and alphacephei.com, like Arctolite AI's) and Windows' online speech recognition if you use it

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
