<div align="center">

<img src="../../assets/apps/png/ArctoliteAlmanac.png" alt="Arctolite Almanac icon" width="128">

# Arctolite Almanac

**Tonight's Moon, drawn exactly as it looks, sunrise and every twilight, eclipses for decades ahead and whether you'll see them, seasons, full moons, meteor showers and the planets.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Almanac** answers *"what's the Moon doing?"* at a glance: a big picture of the Moon with the lit part shaped and turned exactly as you'd see it from where you are (lit on the right of a waxing Moon in the north, on the left in the south), its phase name (*Waning Gibbous*), how much is lit, its age, moonrise and moonset and how far away it is. Below: the Sun's day with every twilight and the golden hours, a month of moon phases, **every solar and lunar eclipse for the next 20 years with whether you can see it**, seasons, full moons (supermoons and blue moons), meteor showers and the planets tonight. **Everything is computed on your PC** with the methods of Jean Meeus' *Astronomical Algorithms*; there's no account and nothing to download.

---

## ✨ Features

### 🌕 Today
- **The Moon, drawn for its phase**: the terminator's curve, the bright limb pointing at the Sun as seen from your place, the dark "seas" turned with the Moon
- Phase (**New, Waxing Crescent, First Quarter, Waxing Gibbous, Full, Waning Gibbous, Last Quarter, Waning Crescent**), **illumination %**, **age in days**, where it is in the sky now
- **Moonrise and moonset**, **distance** (km or miles) with a perigee / apogee note
- The **next new moon, first quarter, full moon and last quarter**, and the next perigee and apogee
- **Sunrise, sunset, day length** (and the change from yesterday), **solar noon**
- **Twilight:** civil, nautical and astronomical dawn and dusk, and the **golden hours**
- The **planets tonight** and the **next eclipses**
- Step through days with ‹ ›, a swipe or ← →

### 📅 Calendar
- A month of moons, each day with a small moon of its phase; the days of new, first quarter, full and last quarter marked with their time
- The month's full moon names (Wolf, Snow, Worm… Cold Moon), supermoons and blue moons
- Swipe (or ‹ › / ← →) between months; tap a day to see it on Today

### 🌑 Eclipses
- **Every solar and lunar eclipse for the next 20 years**: total, annular, hybrid, partial or penumbral, the date and the time of greatest eclipse
- **From your place:**
  - lunar eclipses: *visible* (with the Moon's height), *partly* (the Moon rises or sets during it) or *not visible*
  - solar eclipses: whether you'll see it, how much of the Sun is covered and when, and when it starts and ends there
- Where on Earth it's seen and the path of totality or annularity (from NASA's catalogue), lunar totality and partial-phase lengths, Saros series
- Filter: all, solar, lunar, or only those visible from your place

### ✨ Sky
- **Planets tonight**: Mercury, Venus, Mars, Jupiter and Saturn, evening or before dawn, best time, height and direction, rise and set
- **Seasons**: equinoxes and solstices with their exact times (named for your hemisphere)
- **Full moons** for the next year with their traditional names, **supermoons** (closer than 360,000 km) and **blue moons** (the second in a month, or the third of four in a season)
- **Meteor showers**: the next peaks, rates, radiant and how bright the Moon will be that night

### 📍 Place
- Uses **Arctolite Weather's place** (its current location, or its first city) automatically
- Or choose one: search for a town (needs the internet) or **Use My Location** (Windows location)

### 🎨 Looks
- **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)

---

## 🎯 Accuracy

The astronomy lives in `src/Arctolite.Core/Apps/Almanac/` and is unit-tested against published values:

| What | Method | Checked against | Result |
|---|---|---|---|
| Moon's place and distance | Meeus ch. 47 (ELP-2000/82 main terms) | JPL Horizons, 2024–2040 | within 10″ and 50 km |
| Sun's place | Meeus ch. 25 | JPL Horizons | within 35″ |
| Sunrise, sunset, twilight, moonrise, moonset | altitude search with standard refraction (Meeus ch. 15) | USNO, 5 cities from 64° N to 34° S | within 1 minute |
| New, full and quarter moons | Meeus ch. 49 | USNO 2026 | within 1 minute |
| Equinoxes and solstices | Meeus ch. 27 | USNO 2025, 2026, 2030, 2040 | within 1 minute |
| Eclipses: time and type | Meeus ch. 54 | NASA (Espenak) 2021–2050, all 133 | every one found, same type, within 1.1 minutes |
| Eclipse from your place | the Sun's and Moon's topocentric discs | 2024 (Dallas total, New York 90 %), 2026 (London 91 %) | within a few percent |
| Planets | Keplerian elements with secular terms (Schlyter) | JPL Horizons | within 0.03° |


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** Arctolite Almanac is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --almanac`). There's no separate download any more; your data and settings carry over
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
| `1` / `2` / `3` / `4` | Today / Calendar / Eclipses / Sky |
| `←` / `→` | Previous / next day (Today) or month (Calendar) |
| `T` | Back to today |
| `F11` | Full screen |
| `Esc` | Close the sheet or menu |

---

## ⬇️ Open it

Arctolite Almanac is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home, or run `Arctolite.exe --almanac`. **No admin rights needed.**

- Settings live in `%LOCALAPPDATA%\Arctolite\Almanac`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The window is `src/ArctoliteLaunch/UI/Apps/Almanac/`. `AlmanacToday.Card(utc, place, timeZone)` in Core returns everything on the Today page as plain data, ready for a launcher widget.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Times are shown in **this PC's time zone**, also for a place chosen elsewhere in the world
- Rise and set times are for a flat horizon at sea level; hills and buildings make them later (rise) or earlier (set)
- Eclipse regions and paths come from NASA's table for 2021–2050; the computation itself covers any year
- **Never look at the Sun without certified eclipse glasses**, even when most of it is covered

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Eclipse regions: *"Eclipse Predictions by Fred Espenak, NASA's GSFC"*. See [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft, Apple or NASA.</sub></div>
