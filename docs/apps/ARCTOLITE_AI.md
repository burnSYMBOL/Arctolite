<p align="center"><img src="../../docs/github/svg/ai-hero.svg" alt="Arctolite AI" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteAI.png" alt="Arctolite AI icon" width="128">

# Arctolite AI

**A private AI that runs on your PC, searches the web for you, uses 47 built-in tools, answers offline too, and shows where every fact came from.**

<p>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite AI** is a chat assistant that runs entirely on your own PC: no account, no subscription, no cloud. Pick one of **55 models** (Gemma, Qwen, Llama, Phi, Mistral, Granite and more, with the ones *recommended for this PC* first) and it runs it with **llama.cpp**. When web search is on it does what you'd do yourself: it searches, opens the top pages at once, pulls out the passages that answer your question and writes **one answer** with **clickable `[1]` `[2]` citations**. **47 built-in tools** answer sums, dates, conversions and passwords instantly and bring in weather, Wikipedia, papers, holidays and more from open data services. With no internet it still answers from this PC, and from an **offline Wikipedia** if you download one. It can **look at your pictures**, read your **documents and folders**, **talk with you**, read your **calendar, reminders, mail, notes and feeds** when you ask, and it's one tap away in the other Arctolite apps.

---

## ✨ Features

### 🧠 Models you choose
- **55 models** (3.1), each downloaded **only when you pick it**, resumed if interrupted and checked against a pinned **SHA-256**. The Models sheet puts the ones **recommended for your PC** first (from its memory and graphics card), then every family — Gemma, Qwen, Llama, Granite, SmolLM, Phi, Mistral, DeepSeek R1, OLMo, Falcon, EXAONE, Hermes, gpt-oss — with each model's size, the memory it needs, what it's good at, its licence and badges (*In use*, *Downloaded*, *Recommended*, *Large*, *Sees pictures*, *Always thinks* / *Can think*, *Good with tools*, *Chat only*). **Large** models (20B+ or over 12 GB) are hidden until you switch on **Show large models**, but can still be downloaded and used. The original five:

| Model | Download | Memory while answering* | Good at | Licence |
|---|---|---|---|---|
| **Gemma 3 1B** (default) | 806 MB | about 1.4 GB | Quick questions with web search. Fastest; often wrong on its own | [Gemma Terms of Use](https://ai.google.dev/gemma/terms) |
| **Gemma 3 4B** | 2.5 GB + 851 MB vision part | about 3.3 GB (about 850 MB more while it looks at a picture) | Much better answers, and it **can look at pictures**. About 3× slower than 1B | [Gemma Terms of Use](https://ai.google.dev/gemma/terms) |
| **Qwen3 4B Instruct** | 2.5 GB | about 3.2 GB | The best writer here; strong at maths and code. Answers straight away | Apache-2.0 |
| **Qwen3 4B Thinking** | 2.5 GB | about 3.2 GB | Thinks step by step first: puzzles, maths, planning. Slowest | Apache-2.0 |
| **Qwen3 1.7B** | 1.3 GB | about 1.9 GB | Small and quick, with **thinking you can switch on** | Apache-2.0 |

<sub>* With the default 4K context. All are Q4_K_M GGUF files from Hugging Face. llama.cpp itself adds 14–26 MB the first time.</sub>

<a id="tested-models"></a>

#### All 55 models (3.1)

Every model here is an instruction-tuned GGUF that llama.cpp b13002 runs with the chat template inside the file; each is pinned by size and SHA-256, and every download address was checked. *Good with tools* means its tool calling was measured as reliable. ★ marks the well-tested picks that *Recommended for this PC* chooses from (a pick that fits your PC's memory and graphics card, without being much smaller than it could run). **Large** ones are hidden until *Show large models* is on. *Chat only* models are too small to use tools or web search well.

| Model | Download | Memory* | Notes | Licence |
|---|---|---|---|---|
| SmolLM2 135M | 145 MB | about 750 MB | chat only | Apache 2.0 |
| Gemma 3 270M | 292 MB | about 900 MB | chat only | Gemma Terms of Use |
| Granite 4.0 350M | 378 MB | about 1.0 GB | chat only | Apache 2.0 |
| SmolLM2 360M | 386 MB | about 1.0 GB | chat only | Apache 2.0 |
| Qwen2.5 0.5B Instruct | 676 MB | about 1.3 GB | — | Apache 2.0 |
| Gemma 3 1B ★ | 806 MB | about 1.4 GB | — | Gemma Terms of Use |
| Qwen3 0.6B | 805 MB | about 1.4 GB | can think | Apache 2.0 |
| Llama 3.2 1B Instruct ★ | 808 MB | about 1.4 GB | good with tools | Llama 3.2 Community |
| EXAONE 4.0 1.2B | 812 MB | about 1.4 GB | can think, good with tools | EXAONE (non-commercial) |
| OLMo 2 1B Instruct | 936 MB | about 1.6 GB | — | Apache 2.0 |
| Granite 4.0 1B | 1.0 GB | about 1.6 GB | good with tools | Apache 2.0 |
| SmolLM2 1.7B Instruct | 1.1 GB | about 1.7 GB | — | Apache 2.0 |
| Falcon3 1B Instruct | 1.1 GB | about 1.7 GB | — | TII Falcon 2.0 |
| Qwen2.5 1.5B Instruct | 1.1 GB | about 1.8 GB | good with tools | Apache 2.0 |
| DeepSeek R1 Distill Qwen 1.5B | 1.1 GB | about 1.8 GB | always thinks, chat only | MIT |
| Qwen3 1.7B ★ | 1.3 GB | about 1.9 GB | can think, good with tools | Apache 2.0 |
| Granite 3.3 2B Instruct | 1.5 GB | about 2.3 GB | — | Apache 2.0 |
| EXAONE 3.5 2.4B Instruct | 1.6 GB | about 2.4 GB | — | EXAONE (non-commercial) |
| SmolLM3 3B | 1.9 GB | about 2.7 GB | can think | Apache 2.0 |
| Qwen2.5 3B Instruct | 1.9 GB | about 2.7 GB | good with tools | Qwen Research (non-commercial) |
| Granite 4.0 H Micro | 1.9 GB | about 2.7 GB | good with tools | Apache 2.0 |
| Falcon3 3B Instruct | 2.0 GB | about 2.8 GB | — | TII Falcon 2.0 |
| Llama 3.2 3B Instruct ★ | 2.0 GB | about 2.8 GB | good with tools | Llama 3.2 Community |
| Hermes 3 (Llama 3.2 3B) | 2.0 GB | about 2.8 GB | good with tools | Llama 3.2 Community |
| Granite 4.0 Micro ★ | 2.1 GB | about 2.9 GB | good with tools | Apache 2.0 |
| Ministral 3 3B Instruct | 2.1 GB | about 2.9 GB | good with tools | Apache 2.0 |
| Phi-3.5 Mini Instruct | 2.4 GB | about 3.1 GB | — | MIT |
| Qwen3 4B Instruct ★ | 2.5 GB | about 3.2 GB | good with tools | Apache 2.0 |
| Qwen3 4B Thinking | 2.5 GB | about 3.2 GB | always thinks, good with tools | Apache 2.0 |
| Phi-4 Mini Instruct ★ | 2.5 GB | about 3.2 GB | — | MIT |
| Gemma 3 4B ★ | 2.5 GB | about 3.3 GB | sees pictures | Gemma Terms of Use |
| Granite 4.0 H Tiny ★ | 4.2 GB | about 5.2 GB | good with tools | Apache 2.0 |
| Mistral 7B Instruct v0.3 | 4.4 GB | about 5.4 GB | — | Apache 2.0 |
| OLMo 2 7B Instruct | 4.5 GB | about 5.5 GB | — | Apache 2.0 |
| Falcon3 7B Instruct | 4.6 GB | about 5.6 GB | — | TII Falcon 2.0 |
| Qwen2.5 7B Instruct | 4.7 GB | about 5.7 GB | good with tools | Apache 2.0 |
| DeepSeek R1 Distill Qwen 7B | 4.7 GB | about 5.7 GB | always thinks | MIT |
| Llama 3.1 8B Instruct ★ | 4.9 GB | about 6.0 GB | good with tools | Llama 3.1 Community |
| Hermes 3 (Llama 3.1 8B) | 4.9 GB | about 6.0 GB | good with tools | Llama 3.1 Community |
| Granite 3.3 8B Instruct | 4.9 GB | about 6.0 GB | — | Apache 2.0 |
| Qwen3 8B ★ | 5.0 GB | about 6.0 GB | can think, good with tools | Apache 2.0 |
| DeepSeek R1 0528 (Qwen3 8B) | 5.0 GB | about 6.0 GB | always thinks | MIT |
| Ministral 3 8B Instruct | 5.2 GB | about 6.2 GB | good with tools | Apache 2.0 |
| Gemma 3 12B ★ | 7.3 GB | about 8.7 GB | sees pictures | Gemma Terms of Use |
| Ministral 3 14B Instruct | 8.2 GB | about 9.6 GB | good with tools | Apache 2.0 |
| Qwen2.5 14B Instruct | 9.0 GB | about 10.3 GB | good with tools | Apache 2.0 |
| Qwen3 14B ★ | 9.0 GB | about 10.4 GB | can think, good with tools | Apache 2.0 |
| Phi-4 (14B) ★ | 9.1 GB | about 10.4 GB | — | MIT |
| gpt-oss 20B ★ | 12.1 GB | about 13.9 GB | **large**, always thinks, good with tools | Apache 2.0 |
| Mistral Small 3.2 24B ★ | 14.3 GB | about 16.1 GB | **large**, sees pictures, good with tools | Apache 2.0 |
| Gemma 3 27B ★ | 16.5 GB | about 18.3 GB | **large**, sees pictures | Gemma Terms of Use |
| Qwen3 30B-A3B Instruct ★ | 18.6 GB | about 20.4 GB | **large**, good with tools | Apache 2.0 |
| Qwen3 30B-A3B Thinking | 18.6 GB | about 20.4 GB | **large**, always thinks, good with tools | Apache 2.0 |
| Granite 4.0 H Small | 19.5 GB | about 21.2 GB | **large**, good with tools | Apache 2.0 |
| Qwen2.5 32B Instruct | 19.9 GB | about 21.6 GB | **large**, good with tools | Apache 2.0 |

<sub>* Memory with the default 4K context, rounded up. Downloads are Q4_K_M files (Q8_0 for the tiniest, MXFP4 for gpt-oss); a model that sees pictures also downloads its vision part. **Non-commercial** licences (Qwen2.5 3B, EXAONE) and the Gemma, Llama and Falcon terms are shown with a link on each model's card before downloading.</sub>

- The **model chip** in the top bar switches models; **Settings › Models** downloads (with pause and cancel), uses and deletes them, and warns when your PC has less free memory than a model needs. Google's **Gemma Terms of Use** are shown before a Gemma model is downloaded. Or tap **Use my own .gguf model…**
- **Answer with another model** for one question (`Ctrl+M`) or again under an answer, and **compare** two answers side by side. Every version of an answer is kept (‹ 1/2 ›), and each says which model wrote it
- Thinking models show their reasoning in a folded **Thought for N s** section above the answer

### ✈️ Answers without Wi-Fi (3.1)
- With no connection (or **Never use the internet** on), answers come from this PC and start with *Answering offline*: sunrise and sunset, the moon, **eclipses seen from a place** (“When is the next solar eclipse visible in Ohio?”), days until a date, holidays, time zones, unit conversion, the **periodic table** (“What's the atomic number of iron?”), maths — all built in
- **Settings › Offline features** downloads more: a **places pack** (every town of 15,000+ people, GeoNames, ~3 MB) and an **offline Wikipedia** (Kiwix): top articles (297 MB), Simple English (530 MB), the top million (5.2 GB) or everything (14 GB). General questions (“what is a crocodile?”, “when was the American Revolutionary War?”) are then answered from it and cited as **Offline Wikipedia**; when web search fails online, it's used as a fallback too

### 🧰 47 built-in tools
Tools run before the model and show their results as **cards** above the answer. **Instant** tools (⚡) need no model at all: the card *is* the answer. The others give the model a short source it cites like a web page. Type **`/`** in the empty box (or press `Ctrl+/`) to pick one, or start your question with its command. Each has its own switch in **Settings › Tools**.

| Category | Tools (command) | Data from |
|---|---|---|
| **Math and money** | ⚡ Calculator `/calc`, ⚡ Scientific `/sci`, ⚡ Units `/convert`, ⚡ Percentages & tips `/percent`, ⚡ Loans & interest `/loan`, ⚡ BMI `/bmi`, ⚡ Roman numerals `/roman`, ⚡ Random & dice `/random`, ⚡ Currency `/currency` | Worked out on your PC; currency from Frankfurter (European Central Bank rates) and open.er-api.com |
| **Time** | ⚡ Date calculator `/date`, ⚡ World clock `/time`, Public holidays `/holiday` | Your PC; Nager.Date |
| **Weather, sky and science** | Weather `/weather`, Air quality `/air`, ⚡ Sunrise & sunset `/sun`, ⚡ Moon phase `/moon`, ⚡ Eclipses `/eclipse`, ⚡ Periodic table `/element`, Earthquakes `/quake`, NASA images `/nasa`, Scientific research `/research`, arXiv papers `/arxiv`, ⚡ Citations `/cite` | Open-Meteo; computed on your PC (places from the built-in list, the places pack or an online lookup); USGS; NASA Image and Video Library; OpenAlex; arXiv; Crossref |
| **Reference and places** | Wikipedia `/wiki`, Dictionary `/define`, Books `/books`, News headlines `/news`, Location search & distance `/place`, Country facts `/country` | Wikipedia; Free Dictionary API (Wiktionary); Open Library; publishers' RSS feeds; OpenStreetMap Nominatim; Wikidata |
| **Data** | Economic data `/econ`, ⚡ Market quotes `/stocks` *(off by default)*, CSV analysis `/csv`, Spreadsheet calculations `/xlsx` | FRED and the World Bank; Yahoo Finance's unofficial chart data; your attached file |
| **Developer and text** | ⚡ Hashing `/hash`, ⚡ UUIDs `/uuid`, ⚡ Passwords `/password`, ⚡ Encode & decode `/encode`, ⚡ JSON `/json`, ⚡ Text tools `/text`, ⚡ QR codes `/qr`, ⚡ Colours `/color`, ⚡ Number bases `/base`, GitHub `/github`, Python packages `/pypi`, JavaScript packages `/npm`, Website info `/site`, ⚡ IP address `/ip` *(off by default)* | Your PC; the GitHub, PyPI and npm APIs; the site itself; ipify and ipwho.is |

- **Market quotes** (delayed; information only, not investment advice) and **IP address lookup** (it tells those services your address) are **off until you turn them on**
- A **home place** in Settings › Tools answers weather questions that don't name a place; without one, your place in Arctolite Weather is used
- Every request names Arctolite AI in its User-Agent and backs off for a while when a service asks it to slow down. No tool needs a key or an account

### 🌐 Web search with sources
- **Web search** is on by default (the globe, or `Ctrl+Shift+S`). No account and no API key: the search goes straight from your PC to the search sites
- **Automatic fallback:** Google → DuckDuckGo → Bing → Brave → Startpage → Yahoo → Yandex. A site that shows a **CAPTCHA**, bot check, consent or JavaScript wall, rate-limits, or finds too little is skipped with a cool-down that grows each time. **Settings › Web search** shows each provider's health and has **Try every provider again**
- **Focus modes:** **Web**, **News**, **Academic** (OpenAlex and arXiv), **Reddit**, **YouTube**, **Code** (Stack Overflow, GitHub, MDN, Microsoft Learn, Python docs) and **Wikipedia**, per question from the chip in the question box or as the default
- A **time filter** (past day, week, month, year), **preferred sites** (searched first and ranked higher) and **blocked sites** (never read or cited)
- **Ask about a page:** paste a web address, alone or with a question, and it reads that page instead of searching. YouTube videos are read from their transcript (or description), Reddit threads from their comments, Stack Overflow and Wikipedia through their own APIs
- The top **3–5 pages are read at the same time**, without menus, ads and cookie bars; **BM25** picks the best passages; the model writes **one streamed answer**. **Pictures** for web and news questions (Wikimedia Commons, Openverse) appear in a strip
- **Short follow-ups** ("and in 2023?") reuse the previous answer's pages when they cover the question, and search again when they don't
- **Prompt-injection protection:** sentences in pages and files that try to give the model orders are removed before it reads them
- Searches and pages are **saved for a while** (1 hour to 1 week), so asking again is instant

### 📄 Your files and pictures
- **Attach** up to **5 documents** per question (paper clip, drag and drop, or paste): **PDF, Word, Excel, text, Markdown, CSV and web pages**. Send without typing and it summarises them. A **long document** is summarised part by part (up to 8 parts), so all of it is covered
- **Search my files:** choose folders in **Settings › Search my files** and they're indexed in the background (only new and changed files; up to 5,000 files of up to 20 MB). Turn on the **My files** chip to answer from them. The index reads PDF, Word, Excel, PowerPoint, OpenDocument text, ePub, email (.eml), RTF, web pages, text, Markdown, CSV/TSV, JSON, XML, YAML, INI and log files
- **Page citations:** a cited PDF opens in **Arctolite Reader at that page**
- **Pictures:** attach up to **4** with the picker, by drag and drop or pasting, from **Arctolite Camera** or from a **Windows screen snip**. They're scaled down to 1,280 px and answered by **Gemma 3 4B**, the model that can see (download it in Settings › Models first)

### 💬 Chat
- **Markdown answers** with tables, code blocks (with a copy button) and **maths** (LaTeX is shown as readable formulas)
- Under each answer: **Copy**, **Read aloud**, **Regenerate**, **Continue** (for an answer that was stopped or cut off), another model, **follow-up questions** and a **citation check** (sentences without a source are pointed out; numbers that don't exist are hidden). In its menu: **Save to Notes**, **Make a reminder**, **Add to calendar** and **Export as Markdown**
- **Private chats** (`Ctrl+Shift+N`): nothing is saved, not even caches of your documents
- **Branches:** touch and hold a question for **Edit as a new branch**; the original stays as it was
- **Prompt presets:** Summarise, Explain simply, Rewrite, Translate to…, Email reply, Key points, Pros and cons. Edit, add and reorder them in settings
- **Answer length** (short, normal, detailed), style, and your own instructions
- The question box **stays above the touch keyboard** and grows with what you type; `↑` edits the last question

### 🗂 History
- Every chat is saved on this PC, **pinned first**, grouped by date, with **folders** and **tags**
- **Search chats** (`Ctrl+K`) searches every message
- Swipe to **pin** or **delete** (with *Undo*), touch and hold to **rename**, move to a folder, tag, or **export** as Markdown, to Arctolite Notes or as a PDF
- **Delete chats automatically** after a while you choose (pinned chats are kept)

### 🎙 Speak, listen and talk
- **Read aloud** with **Windows' own voices** by default: no download, the word being read is highlighted, with speed and pitch. Turn on **Read answers aloud** to hear each answer as it's written
- **Natural voices (Piper)**, optional: about 22 MB plus about 63 MB per voice (114 MB for *high quality*), downloaded the first time. Since 3.1 there are **63 voices in 29 languages**, shared with Arctolite Bible and Translate: **Samples, more voices and languages…** opens the voice picker, where you play a sample before downloading, download or delete voices and set the speed. The English ones you'll see first:

| Voice | Accent | Licence |
|---|---|---|
| **Linda** (default) | US English, female | Public domain (LJ Speech) |
| **Kristin** | US English, female | Public domain |
| **Norman** | US English, male | Public domain |
| **John** | US English, male | Public domain |
| **Cori** | British English, female | Public domain |
| **Lessac** | US English, female | Research use only |
| **Amy** | US English, female | Non-commercial (fine-tuned from Lessac) |
| **Ryan** | US English, male | Non-commercial (CC BY-NC-SA 4.0) |

Every voice shows its licence in the picker. Only these can be used for anything: Linda, Kristin, Norman, John, Bryce and Cori (public domain, some also in *high quality*), NST (Swedish) and Rapunzelina (Greek, both CC0). The rest, most of the other languages included, are fine-tuned from Lessac or trained on non-commercial or AGPL data, so they're for **personal use only**. Windows 11's own **Natural** voices (Narrator's Aria, Jenny, Guy…) **can't be used by apps**: Windows only lets Narrator use them.

- **Speak your question** with the microphone: tap it, or **hold it while you talk**. On x64 PCs **Vosk** recognises speech offline (about 56 MB the first time); on ARM64 Windows' dictation is used
- **Voice chat** (`Ctrl+Shift+V`): a spoken conversation with a live transcript. It answers when you stop speaking (choose a pause of 0.5–2 s); Space interrupts, `M` mutes, "goodbye" or `Esc` ends. **Interrupt by talking** is optional (use headphones)
- **Wake phrase** (optional): say "Hey Arctolite" while the window is open

### 🧩 Part of the suite
- **Your apps as tools:** *My calendar*, *My reminders*, *My mail* (what Arctolite Mail has already downloaded; it never signs in), *My notes*, *My feeds*, *Weather here* and *Now playing*: "am I free Friday afternoon?", "summarise my unread mail", "what's playing?"
- **Actions you confirm:** "remind me to call mum at 6" shows a card with a button; nothing is added to Reminders, Calendar or Notes until you tap **Confirm**
- **Ask Arctolite AI** from **Browser** (ask about, summarise or translate a page), **Reader** (a book, or the selected passage), **Mail** (summarise, draft a reply), **News** (ask about or summarise an article), **Notes** (ask about, improve or translate the selection), **Files**, **Photos** and **Camera** (a file or picture)
- **Quick-ask bar:** a small bar at the top of the screen that answers right there. `Ctrl+Alt+A` by default (or `Ctrl+Shift+Space`, `Win+Alt+Space`); **`Ctrl+Alt+V`** asks about the text or picture on the clipboard. Its questions go to a chat called "Quick questions"
- **Spotlight answers:** in Arctolite's search, a short answer appears under **Ask Arctolite AI** when the model is already loaded
- **Morning briefing** (off by default): the weather, today's events, reminders due and your feeds' top stories, at a time you choose, with a notification
- **Watched topics:** up to 20 topics searched every 6 hours, daily or weekly; a notification when new pages turn up
- These run while **Arctolite** is running (Settings › *Your apps, briefing and topics*)

### ⚙️ Tuned for ordinary laptops
- Made for a PC like a **10th-gen Core i5 with 8 GB**. Context of **2K, 4K (default) or 8K** tokens; **Compact memory** (on by default) halves the model's working memory, so 8K fits on 8 GB
- **Battery saver** (on battery, by default): fewer threads, fewer pages read, no follow-up suggestions, and the model unloads sooner
- **Processor: Automatic** (default) / **Graphics chip** / **Processor**. Automatic checks once, in the background while the model is idle: a capable graphics chip (Intel Iris Xe, Arc, UHD; AMD; NVIDIA — with the Vulkan driver), then the verified Vulkan build of llama.cpp and its device list, then a short speed test on both. The graphics chip is used (all layers, `-ngl 99`) when it's at least 1.2× faster per typical answer — on battery too, since a faster answer uses less energy. A failure (start, warm-up or answer) switches back to the processor and is remembered. The measured speeds are shown under the choice
- **Test speed** times the processor and the graphics chip (Vulkan) and tells you which is faster (Automatic follows the result). **Fast mode** reads 3 pages, and less of each
- **Prompt cache:** the fixed instructions come first in every prompt (the date after them), so `llama-server` reuses them; the processed instructions are also saved to a small file once and restored in milliseconds after the model reloads or after other requests (follow-up suggestions) used the cache
- **Draft with Gemma 3 1B** can speed up Gemma 3 4B; **Keep vision loaded** makes the first picture quicker; **Load the model when Arctolite AI opens** (on by default)
- **Free memory when the AI is idle** (Settings › AI, and Performance here): after 2, 5 (default), 15 or 30 minutes without questions — or Never — `llama-server` is stopped and its 1–4 GB freed; it loads again by itself when you open the AI island, start typing or speaking, or ask (never during an answer, voice chat or tool run, while the window is in front, or with the local API on). Offline speech models are let go after 3 idle minutes the same way
- A **resource monitor** shows the model's memory and processor use; `llama-server` runs in a Windows Job Object, so it closes with Arctolite AI even if the app crashes

---

## 🧭 How an answer is made

```mermaid
flowchart LR
    Q([Your question]) --> T[Built-in tools<br/>best matches, in parallel]
    T -- instant answer --> A
    Q --> W{Where from?}
    W -- web or focus --> S[Search<br/>Google → DuckDuckGo → … → Yandex<br/>or the focus's own sources]
    W -- a web address --> U[Read that page]
    W -- short follow-up --> F[Previous answer's pages]
    W -- My files --> L[Your library index]
    D[Attached files<br/>and pictures] --> X
    S --> R[Read the top pages<br/>at the same time]
    R --> X[Readable text,<br/>injections removed]
    U --> X
    F --> X
    L --> X
    T --> P
    X --> B[BM25: the best passages]
    B --> P[One prompt with numbered sources]
    P --> M[Your model in llama.cpp<br/>one streamed pass]
    M --> A([Answer with clickable 1 2 3 citations])
```

The model doesn't search or browse by itself: it writes the answer from the passages and tool results it's given.

**Measured** with Gemma 3 1B on an Apple Silicon Mac, on the processor only, with the default settings: the first words of a web answer in 3.8–5.4 s, the whole answer in 6–10 s, 70–90 tokens/s, with `llama-server` using about 1.4–1.6 GB. The 4B models are roughly three times slower. A Windows laptop with a 10th-gen Core i5 is slower still; it hasn't been measured on one yet.

---

## 🔐 Privacy

- **Stays on your PC:** your questions, answers, chats, attached files and pictures, your library index, what you say into the microphone (Vosk on x64), and what the suite tools read from Calendar, Reminders, Mail, Notes and News. Nothing is sent to Arctolite, Google's or Alibaba's AI services or any other AI service, and there's no telemetry
- **Goes over the network only when needed:**
  - with web search on, **your question as a search** to the search sites in your list (one at a time, until one gives good results) or to the focus mode's own source (OpenAlex, arXiv, Stack Exchange, Wikipedia), and **downloads of the pages** it reads and the pictures it shows. Those sites see your IP address, as when you search in a browser
  - **tools that need the internet** send what they look up (a place, a word, a package name…) to their service. Market quotes and IP lookup stay off until you turn them on
  - **downloads** you choose: llama.cpp (github.com), the models and Piper voices (huggingface.co), Vosk (github.com) and its English model (alphacephei.com), Piper (github.com)
  - **site icons** next to sources, from each site itself (can be switched off)
  - **watched topics** are searched on their schedule, and the **morning briefing** fetches the weather and your feeds
  - **ARM64 dictation** uses Windows' online speech recognition, which sends your voice to Microsoft
- **Never use the internet** (Settings › Web search) turns all of that off: answers come from the model and your own files only
- The **network log** (Settings › Privacy & history) lists the last 500 requests: when, why, which site and how much
- **Lock** Arctolite AI with **Windows Hello** or the app-lock PIN; chats stay hidden until you unlock
- The **local API** is off by default. When on, it listens on `127.0.0.1` only and needs its key
- Everything is kept in `%LOCALAPPDATA%\Arctolite\AI`: `ai.db` (chats, saved searches and pages, documents and the library index), `settings.json`, `images\` (pictures you attached), `runtime\` (llama.cpp), `models\` and `speech\`


### 🆕 New in Arctolite 3.1
- **55 models** to choose from; the Models sheet (and the intro's AI page) start with just Gemma 3 1B plus the models you have, and *Show all models (55)* opens the rest, with *Recommended for this PC*, badges, licences and large models behind *Show large models* (see *All 55 models* above)
- **Offline features** (*Settings › Offline features*): eclipses, the periodic table, sunrise and sunset, days until and units work without the internet; a downloadable GeoNames places pack and offline Wikipedia from Kiwix (297 MB to 14.4 GB); answers start with *Answering offline*
- **Natural voices** in 29 languages (63 voices) with the shared voice picker: samples, download, speed
- Damaged offline Wikipedia files can't exhaust memory or break an answer

### New in Arctolite 3.0
- **Built into Arctolite:** Arctolite AI is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --ai`). There's no separate download any more; your data and settings carry over
- **Looks:** Light, Dark and OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- The app no longer has a version of its own: it shares Arctolite's (3.0.0)

### New in Arctolite 2.5
- **Black** (#000000) is the default accent since 3.11 (Arctolite blue, Windows' accent or your own colour are in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Enter` / `Shift+Enter` | Send / new line (then `Enter` adds lines and `Ctrl+Enter` sends) |
| `↑` | Edit the last question (in the empty box) |
| `/` | Tools (in the empty box) |
| `Esc` | Stop the answer, listening or reading aloud |
| `Ctrl+N` / `Ctrl+Shift+N` | New chat / private chat |
| `Ctrl+K` | Search chats |
| `Ctrl+L` | Type a question |
| `Ctrl+/` | Tools list |
| `Ctrl+M` | Answer the next question with another model |
| `Ctrl+Shift+S` | Web search on or off |
| `Ctrl+Shift+V` | Voice chat (Space interrupts, `M` mutes, `Esc` ends) |
| `Ctrl+,` | Settings |
| `F1` | Keyboard shortcuts |
| `F11` | Full screen |
| `Ctrl+Alt+A` / `Ctrl+Alt+V` | Quick-ask bar / ask about the clipboard (anywhere in Windows) |

---

## ⬇️ Open it

Arctolite AI is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home, or run `Arctolite.exe --ai`. **No admin rights needed.** The first start offers the one-time download of llama.cpp and Gemma 3 1B (about 830 MB); other models are downloaded when you pick them.

- **Needs:** Windows 10 (version 2004 or later) or Windows 11, x64 or ARM64, and **8 GB of memory**. Gemma 3 1B uses about 1.5 GB while it answers, the 4B models about 3.3 GB
- Open a document or picture: `Arctolite.exe --ai "C:\Reports\Q3.pdf"`. Other arguments after `--ai`: `ask:<question>`, `url:<address>`, `image:<path>`, `briefing`, `voice`
- Arctolite also adds **Ask Arctolite AI** to its search

> Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The engine (models, llama.cpp runtime, web search and focus sources, page reading, BM25, the built-in tools, prompt, SQLite store, documents and library) is `src/Arctolite.Core/Apps/AI/`: it has no WPF, so it runs and is tested on any OS. The window, speech and the suite links are `src/ArctoliteLaunch/UI/Apps/AI/`. llama.cpp, the models and the speech parts aren't in the exe: they're downloaded on first use.

---

## 💡 Known limits

- 🆕 Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- **Small models make mistakes.** Answers can contain wrong facts or contradict themselves, especially with web search off. **Check the cited sources** before you rely on an answer; the 4B models are better than the 1B one, but not infallible
- **YouTube transcripts and Reddit threads** are often blocked for programs by those sites; then the video's description or the search snippet is used instead, and the answer has less to go on
- **Google usually blocks automated searches** (it asks for JavaScript), so it's often skipped and DuckDuckGo or the next site answers. **Bing, Brave and Startpage often show a bot check.** Arctolite AI never tries to get around a CAPTCHA or a block: it moves on
- **Market quotes** come from Yahoo Finance's **unofficial** chart endpoint, which can change or stop without notice; that's one reason the tool is **off by default**. Quotes are delayed and never investment advice
- **ARM64 dictation uses Windows' online speech** (it needs *Online speech recognition* on in *Settings › Privacy & security › Speech*) and sends your voice to Microsoft. On ARM64, Piper runs under Windows' x64 emulation
- Vosk is **English only** in Arctolite AI; Piper voices are offered in 29 languages (3.1) and Windows voices speak the languages you have installed. Arctolite Translate (2.4) uses the same Vosk engine with its own speech models for 18 more languages, and Arctolite Edges' dictation and Voice Memos' transcripts use Arctolite AI's English model
- **Attaching** and **Search my files** take the same document types: PDF, Word, Excel, PowerPoint, OpenDocument text, ePub, email, RTF, web pages, text, Markdown, CSV/TSV, JSON, XML, YAML, INI and logs
- Pictures need **Gemma 3 4B** (3.3 GB with its vision part); 8K context and the 4B models are tight on 8 GB PCs with other apps open
- **llama.cpp needs Microsoft's Visual C++ Runtime** (MSVCP140.dll, VCRUNTIME140.dll, VCRUNTIME140_1.dll), which most PCs already have but some fresh Windows installs don't. Arctolite reads the engine's DLL import tables before it starts it; if the runtime is missing, the intro's AI page, the AI island and Arctolite AI say so and offer **Install it**: Microsoft's official `vc_redist` from `aka.ms/vs/17/release`, run only after its Microsoft signature is checked, with Windows' permission prompt. You can also install it yourself from https://aka.ms/vs/17/release/vc_redist.x64.exe (ARM64: `vc_redist.arm64.exe`). A failed start names the exact missing DLLs; "access denied" is only shown when every file is present
- **DonSeTch** (AGPL-3.0) and **websearch** (xynehq) are still optional search tools you install yourself; neither comes with Arctolite

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, models, voices and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

- **llama.cpp** © the ggml authors, MIT License, downloaded at run time from its GitHub releases (build b13002)
- **Gemma 3 1B and 4B** are provided by Google under the [**Gemma Terms of Use**](https://ai.google.dev/gemma/terms) and its [**Prohibited Use Policy**](https://ai.google.dev/gemma/prohibited_use_policy), downloaded from Hugging Face after you've seen the terms; they aren't part of Arctolite
- **Qwen3 4B Instruct 2507, Qwen3 4B Thinking 2507 and Qwen3 1.7B** by the Qwen team (Alibaba Cloud), **Apache License 2.0**, downloaded from Hugging Face
- The other models (Llama, Granite, SmolLM, Phi, Mistral, DeepSeek, OLMo, Falcon, EXAONE, Hermes, gpt-oss, more Gemma and Qwen) each keep their own licence, linked on their card; Qwen2.5 3B and EXAONE are **non-commercial**
- **Offline Wikipedia** text is CC BY-SA 4.0 (packaged by Kiwix); the **places pack** is GeoNames, CC BY 4.0; **ZstdSharp** (MIT) reads the Wikipedia files
- **AngleSharp** (MIT), **Microsoft.Data.Sqlite** (MIT) with **SQLite** (public domain), **PdfPig** (Apache-2.0), **ZXing.Net** (Apache-2.0, for QR codes)
- **Vosk** (Apache-2.0) and **Piper** (MIT) with their models and voices, each under its own license (public domain, research-only or non-commercial: see the voice table), downloaded on first use
- Tool data: Open-Meteo (CC BY 4.0), OpenStreetMap (© OpenStreetMap contributors, ODbL), Wikipedia and Wiktionary (CC BY-SA), Wikidata and OpenAlex (CC0), Stack Exchange (CC BY-SA) and the other services in the notices, each under its own terms

Search sites and data services are used as ordinary public services, under their own terms. Arctolite isn't affiliated with Google, Alibaba, Microsoft or any search site or data provider.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
