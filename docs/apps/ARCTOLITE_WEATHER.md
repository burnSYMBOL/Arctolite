<p align="center"><img src="../../docs/github/svg/weather-hero.svg" alt="Arctolite Weather" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteWeather.png" alt="Arctolite Weather icon" width="128">

# Arctolite Weather

**Hourly and 10-day forecasts, radar and air quality under skies that move with the weather.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Weather** is the iPhone weather app on Windows: swipe between your places, each one a full-screen sky that **moves with the weather** (drifting clouds, falling rain and snow, lightning, twinkling stars), with the **hourly** and **10-day** forecasts, **air quality**, **UV**, **sunrise and sunset**, **wind**, **precipitation**, **feels like**, **humidity**, **visibility** and **pressure** below. Tap the **radar** for an animated map of rain over the last two hours and the next one. Free forecasts from Open-Meteo: no account, no API key, no ads.

---

## ✨ Features

### 📍 Your places
- **My Location** first (roughly from your internet connection, or precisely from Windows location if you allow it), then any cities you add: *Paris*, *Austin, TX*, *Springfield, Illinois*
- **Swipe sideways** between places (or use the dots and arrows); the **places list** shows each one as a card with its sky, time and temperature; swipe left to delete, touch and hold to reorder

### 🌦 The forecast
- Big temperature, condition and today's high and low
- **Hourly forecast** for 25 hours with a one-line summary (*Rain likely around 15:00.*, *Drying out around 18:00.*)
- **10-day forecast** with a colour range bar and a dot for *now*
- Tiles: **Air quality** (US AQI with PM2.5 and advice), **UV index**, **Sunrise / Sunset** with the sun's arc, **Wind** with a compass and gusts, **Precipitation**, **Feels like**, **Humidity** with the dew point, **Visibility** and **Pressure**

### 🗺 Radar
- A **precipitation radar** card for every place; tap it (or press `M`) for an **animated map** of the last two hours plus the short-term forecast, with play / pause and a time slider

### ✨ Moving skies
- A live, full-window sky for every kind of weather, day and night, behind the title bar, the forecast and its translucent cards: **rain in depth that slants with wind gusts and splashes on the ground and on the cards' top edges, drizzle, snow with out-of-focus near flakes, sleet, hail, drifting fog, thunderstorms whose lightning lights up the clouds, the Sun with rays, god rays and lens flare, or twinkling stars, the Moon and shooting stars**. The layers move at different speeds as you scroll, and swiping to another place fades in that place's sky. Up to 60 frames a second (30 with battery saver); it pauses while Weather is minimized. Only *Moving sky* (Weather settings, which also shows whether it's running and why not) and Arctolite's *Reduce motion* keep it still

### ⚙️ Your units
- **°C / °F**, **km/h / mph / m/s / knots**, **mm / inches**, or *Automatic* (following Arctolite's weather widget or your Windows region)
- Refreshes every 15 minutes while open, and with pull down or `F5`
- Looks for the places list, menus and map: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, has every Arctolite app; open Weather from its tile on Home or with `Arctolite.exe --weather`. There's no separate Weather download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back). Frosted and Gray are gone, and bars, menus and sheets are solid
- Per-app version numbers are retired: Weather shares Arctolite's version

### New in Arctolite 2.5
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `←` / `Page Up` | Previous place |
| `→` / `Page Down` | Next place |
| `1`–`9` | Jump to place 1–9 |
| `L` | Places list |
| `M` | Radar map |
| `Ctrl+N` | Add a city |
| `F5` / `Ctrl+R` | Refresh |
| `Shift` + mouse wheel | Scroll the hourly strip |
| `F11` | Full screen |
| `Esc` | Close the places list, a sheet or the radar window |

---

## ⬇️ Open it

Arctolite Weather is built into **Arctolite**: get `Arctolite-x64.exe` (Intel / AMD) or `Arctolite-ARM64.exe` (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap Weather's tile on Home, or run `Arctolite.exe --weather`. **No installer needed, no admin rights.**

- Open a city straight away: `Arctolite.exe --weather "Lisbon"`
- Places and settings live in `%LOCALAPPDATA%\Arctolite\Weather`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Weather/` and `src/Arctolite.Core/Apps/Weather/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Weather, air quality and city search come from **Open-Meteo** (CC BY 4.0, credited in the app), with OpenStreetMap's Nominatim as a fallback for city names. Radar is from **RainViewer**, map tiles from **OpenStreetMap / CARTO**, and the animated map uses **Leaflet** loaded from unpkg.com (so it needs that site to be reachable, plus WebView2)
- **My Location** uses your IP address (ipwho.is or ipapi.co) for a city-level guess; **Precise location** needs Windows Location turned on for desktop apps (Settings › Privacy & security › Location). Only coordinates or a city name are sent to the weather service
- Air quality shows the **US AQI**; RainViewer's free radar stops at a fairly coarse zoom level
- Forecasts refresh only while Weather is open

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

Weather data by **Open-Meteo.com** (CC BY 4.0). Radar © **RainViewer**. Map data © **OpenStreetMap** contributors, tiles © **CARTO**. The radar map uses **Leaflet** (BSD-2-Clause).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
