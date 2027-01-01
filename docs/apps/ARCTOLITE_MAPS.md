<div align="center">

<img src="../../assets/apps/png/ArctoliteMaps.png" alt="Arctolite Maps icon" width="128">

# Arctolite Maps

**Google Maps with big, touch-friendly controls: search, directions, layers and Street View.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Maps** puts **Google Maps' own website** in a window built for fingers. The map fills the middle and works as it does on a phone: **pinch to zoom, drag to pan**, tap places for photos, hours and reviews. Around it, Arctolite adds controls you can hit without aiming: a **big search bar** that remembers your **recent searches** and **saved places**, **round zoom buttons**, **my location**, **layers** (satellite, terrain, traffic, transit, cycling), a **directions sheet** for driving, walking, transit and cycling, **Street View**, and **Home / Work** shortcuts. No account, no API key: it's the same Google Maps you'd open in a browser.

---

## ✨ Features

### 🔎 Search
- A **big search bar** above the map: type a place, an address or a business and press Enter
- **Suggestions while you type**, from your **saved places** and **recent searches** (removable one by one, or all at once)
- Quick buttons for **Home**, **Work**, **My location** and **Saved**
- Paste a **Google Maps link** or **coordinates** (*48.858, 2.294*) and it goes straight there

### 🗺 The map
- **Pinch and pan with your fingers** right on Google's map; swiping never sends the page back by accident
- A column of **56 px round buttons** at the right: **zoom in / out** (Google's own smooth zoom), **my location**, **layers**, **Street View**, **save**
- **My location** uses Windows location and drops a pin where you are (with a clear message and a shortcut to Settings when location is off)
- **Layers**: **Map / Satellite / Terrain**, plus **Traffic, Transit or Cycling** details
- **Street View** at the centre of the map; tap again to go back to the map

### 🧭 Directions
- **From** and **To** with big fields; **From** starts as **My location**
- **Swap** start and destination, and fill either one with one tap from **Home**, **Work** or a **saved place**
- **Drive, Walk, Transit or Bike**; Maps remembers the last one you used
- Opens Google's route planner with alternatives, times and turn-by-turn steps

### ⭐ Saved places
- Tap the **star** to save the place on the map (tap again to remove it, with **Undo**)
- The **Saved** sheet: **Home**, **Work** and your places as big rows; touch and hold (or tap **…**) to **rename**, get **directions**, **set as Home / Work** or **remove**
- Stored on your PC only, in `%LOCALAPPDATA%\Arctolite\Maps\maps.json`

### 🔗 Share and more
- **Copy link** to what's on the map (Google's tracking bits removed)
- **Open in Arctolite Browser**
- **Full screen** for a wall-mounted or kitchen tablet
- Looks for Arctolite's controls around the map: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)
- **Map colours**: match the look, or always light or dark. Google Maps' website has no dark map, so **Dark map (approximation)** (in Layers, on by default) darkens it with an inverting filter; satellite, Street View and photos are never darkened. The OpenStreetMap map uses a real dark style

### 🍪 Privacy
- When Google shows its **cookie question**, Maps shows it to you as it is and **never answers for you**. A **Reject all** button above the map presses the page's own *Reject all* only when you tap it
- Links to businesses' websites open in **Arctolite Browser**, not inside Maps
- Notifications, camera and microphone requests from the page are refused

### 📴 Offline maps (OpenStreetMap)
- **Download the area on screen** (Offline maps button): OpenStreetMap vector maps from **OpenFreeMap**, no account or key, kept on your PC; streets, places, paths and labels, zoomed in as far as you like
- Each download follows OpenFreeMap's offline rules: up to **3,000 tiles and 50 MB**, started by you; a bigger area is made smaller to fit (download the parts around it separately)
- When there's **no internet**, Maps switches to the downloaded map by itself; or pick **Show the OpenStreetMap map** any time, and **Downloads only** to never use the internet for it
- **Storage manager**: size of each area and in total, **Update** (when a newer map is out), **Rename**, **Delete**
- Drawn by **MapLibre GL JS** (built in) inside Maps' window

### 📍 Places, lists and nearby
- Saved places get **notes**, **photos** and **lists** ("Lisbon trip"); a list can be **exported as GeoJSON**, its links copied for a message, or **shown on the map** as pins; **Import** reads GeoJSON (also Google Takeout's *Saved Places.json*)
- **Share** a place as a Google Maps or OpenStreetMap link
- **Nearby**: food, coffee, groceries, fuel, EV charging, pharmacy, ATM, bars, hotels, parking, toilets, hospital — from OpenStreetMap (Overpass API), with **Open now** worked out from each place's opening hours
- On the OpenStreetMap map, **touch and hold** a spot to save it or see what's nearby

### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, with every app inside; open Maps from its tile on Home or with `Arctolite.exe --maps`. There's no separate download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- Per-app version numbers are retired: Maps shares Arctolite's version

### New in Arctolite 2.5
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+F` or `/` | Search |
| `Enter` | Search for what's typed |
| `Esc` | Close the suggestions or a sheet |
| `+` / `−` | Zoom in / out |
| `Ctrl+D` | Directions |
| `Ctrl+L` | My location |
| `Ctrl+S` | Save (or unsave) the place on the map |
| `F5` | Reload |
| `F11` | Full screen |

Google's own keyboard shortcuts work too while the map has focus (arrow keys pan, for example).

---

## ⬇️ Open it

Arctolite Maps is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases) and open it. **No admin rights.** Then tap the Maps tile on Home, or run `Arctolite.exe --maps`.

- Open a place straight away: `Arctolite.exe --maps "Brandenburg Gate"`, `Arctolite.exe --maps "geo:52.5163,13.3777?z=16"`, `Arctolite.exe --maps "52.5163, 13.3777"` or a Google Maps link. If Maps is already open, that window goes there instead
- `geo:` links follow the usual form: `geo:lat,lng`, `geo:lat,lng?z=15`, `geo:0,0?q=an address` and `geo:0,0?q=lat,lng(Label)`
- Saved places, recent searches and settings live in `%LOCALAPPDATA%\Arctolite\Maps` (the page's cookies in its `WebView2` folder)

> Windows 11 recommended (Windows 10 version 2004 or later works). Needs the Microsoft Edge **WebView2** runtime (built into Windows 11). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows): `./build.sh` runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`.

The code is `src/ArctoliteLaunch/UI/Apps/Maps/` and `src/Arctolite.Core/Apps/Maps/` (addresses, `geo:` links, saved places; unit-tested).

---

## 💡 Good to know

- 🆕 Arctolite Maps is new and hasn't had much time on real Windows PCs yet. If something doesn't work as described here, please [open an issue](../../issues)
- The map is **Google Maps' public website** shown in Edge's WebView2 engine, used as a normal visitor would; Google's [Terms of Service](https://policies.google.com/terms) and [Maps terms](https://www.google.com/help/terms_maps/) apply. Searches, directions, layers and Street View use Google's documented [Maps URLs](https://developers.google.com/maps/documentation/urls/get-started), which need no API key
- Windows can't draw over the live web page, so while a sheet, menu or the search suggestions are open the map shows as a still picture and comes back when they close
- Google's own search box on the page is left as it is (hiding it would also hide the place details it opens); use either one
- **My location** needs Windows Location turned on for desktop apps (Settings › Privacy & security › Location); without it, directions from *My location* let Google ask where to start
- Signing in to a Google account inside Maps may be refused by Google for embedded browsers; everything else works signed out
- Google's map is darkened by a filter (Dark map, approximation): colours are close to, not exactly, a real dark map

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

Map data, imagery and Street View © **Google** and its data providers, shown on Google's own website under Google's terms.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Google, Microsoft or Apple.</sub></div>
