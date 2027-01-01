<p align="center"><img src="../../docs/github/svg/calculator-hero.svg" alt="Arctolite Calculator" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteCalculator.png" alt="Arctolite Calculator icon" width="128">

# Arctolite Calculator

**The iPhone calculator for Windows touchscreens, with scientific keys, a history tape and a converter.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Calculator** is the iPhone calculator, sized for a Windows touchscreen: big round keys that grow with the window, orange operators, and answers that are actually right (`0.1 + 0.2 = 0.3`). Widen the window and the **scientific keys** slide in; open the **history tape** to reuse any past answer; flip to the **converter** for currencies, lengths, temperatures, data sizes and eight more kinds of units. Paste a whole sum like `12*(3+4)` and it works it out.

---

## ✨ Features

### 🔢 The calculator you know
- The iPhone layout: **AC / C**, **±**, **%**, ÷ × − +, a wide 0, and a big display with the calculation above it
- Normal precedence (`2 + 3 × 4 = 14`), **repeat equals** (`2 + 3 = =` → 8), percent the way phones do it (`200 + 10% = 220`)
- **Exact decimal arithmetic**, scientific notation for huge and tiny numbers, friendly errors (*Can't divide by zero*)

### 🧪 Scientific
- Appears by itself on a wide window (or always / never, from the menu): brackets, memory (**mc m+ m− mr**, kept between sessions), **2nd**, x², x³, xʸ, eˣ, 10ˣ, 2ˣ, 1/x, √, ∛, ʸ√x, ln, log₁₀, log₂, logᵧ, x!, sin / cos / tan and their inverses, sinh / cosh / tanh, e, π, EE, Rand
- **Degrees or radians**; tidy exact results (sin 30° = 0.5, log 1000 = 3)

### 🧾 History tape
- Every calculation, grouped by **Today**, **Yesterday** and date (300 kept)
- **Tap** an entry to reuse its answer; right-click to copy the answer or the whole calculation, or delete it
- Docked beside the keypad on a wide window, floating on a narrow one

### 🔁 Unit and currency converter
- **Currency** (about 160 currencies, daily rates from open.er-api.com, cached and used offline), **Length**, **Area**, **Volume**, **Mass**, **Temperature**, **Speed**, **Time**, **Data**, **Energy** and **Pressure**
- Searchable unit pickers, **Swap units**, and the last pair in each category remembered
- Tap a value to copy it

### 👆 Display gestures
- **Tap** the display to copy the number; **swipe sideways** to delete the last digit; **touch and hold** for Copy / Paste
- **Paste** a number in almost any style (`1,234.5`, `1 234,5`, `$20`, `1.5e3`) or a whole expression (`sin(30) + √16`, `5!`, `2π`)

### ♿ And also
- Every key has a spoken name for screen readers, and the display is announced as it changes
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** Arctolite Calculator is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --calculator`). There's no separate download any more; your data and settings carry over
- **Looks:** Light, Dark and OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- The app no longer has a version of its own: it shares Arctolite's (3.0.0)

### New in Arctolite 2.5
- Going from the **converter back to the calculator** works again (it could leave no keys and the converter's narrow column)
- Operator keys are **iOS orange** by default; *More › Button colour* makes them your accent or any colour
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour are in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `0`–`9`, `.` or `,` | Digits and the decimal point |
| `+` `-` `*` `/` (or `x` `×` `÷`) | Operators |
| `%` | Percent |
| `^` | Power |
| `(` `)` | Brackets |
| `!` | Factorial |
| `p` | π |
| `=` / `Enter` | Equals |
| `Backspace` | Delete the last digit |
| `Delete` | Clear entry (C), then all (AC) |
| `Esc` | Clear all (AC) |
| `F9` | ± |
| `Ctrl+C` / `Ctrl+V` | Copy / paste |
| `Ctrl+H` | History |
| `F11` | Full screen |

---

## ⬇️ Open it

Arctolite Calculator is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home, or run `Arctolite.exe --calculator`. **No admin rights needed.**

- History and settings live in `%LOCALAPPDATA%\Arctolite\Calculator`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Calculator/` and `src/Arctolite.Core/Apps/Calculator/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- The display always uses **`.` for decimals** (and `,` for thousands), whatever your Windows region; typing `,` also enters a decimal point
- Currency rates are the provider's **daily** rates, not live market prices; they need the internet once, then work offline with their age shown. Nothing personal is sent
- The converter uses the basic keypad (no brackets, powers or factorials there)
- History, memory and cached rates live in `%LOCALAPPDATA%\Arctolite\Calculator`

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

Exchange rates are provided by **open.er-api.com** (ExchangeRate-API's free open access).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
