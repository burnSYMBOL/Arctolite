# Third-party notices

Arctolite's own code is under the MIT License (see `LICENSE`). `Arctolite.exe` (x64 and ARM64, every Arctolite app built in) is a
self-contained .NET 10 single-file app; it includes the libraries below, which keep their own licenses. Versions are
the ones referenced in `src/ArctoliteLaunch/ArctoliteLaunch.csproj`, `src/Arctolite.Core/Arctolite.Core.csproj` and
`src/Arctolite.Media/Arctolite.Media.csproj`.

## Libraries

### libVLC 3.0.24 (Arctolite Player's video engine)
Arctolite Player (built into Arctolite.exe) includes **libVLC** and its plugins, © VideoLAN and the VLC authors,
licensed under the **GNU Lesser General Public License v2.1 or later** (https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html).
The engine is unpacked as separate DLLs to `%LOCALAPPDATA%\ArctoliteLaunch\libvlc` (or `%LOCALAPPDATA%\ArctolitePlayer\libvlc`) and can be replaced.
Source code: https://code.videolan.org/videolan/vlc — binaries from the VideoLAN.LibVLC.Windows package.

**Arctolite Player for Mac** has the libraries and most modules of the official VLC 3.0.24 for Apple Silicon in `Contents/Resources/vlc`, with
their licences (some modules contain GPL libraries, such as x264, so used together the whole is under the GPL 2 or later), and Arctolite's own
module `libarctolite_display_plugin.dylib` (LGPL 2.1 or later; source: `mac/Apps/Player/Display`, built against VLC's module headers in `Display/vlc`).

### LibVLCSharp 3.10.2
© VideoLAN, LGPL-2.1-or-later (https://code.videolan.org/videolan/LibVLCSharp).

### TagLib# (TagLibSharp 2.3.0, Arctolite Music)
© the TagLib# authors, **GNU Lesser General Public License v2.1** (https://github.com/mono/taglib-sharp).
It is used unmodified and dynamically linked: it stays its own assembly, `TagLibSharp.dll`, inside the single-file bundle
(not merged into Arctolite's code), so it can be swapped for a compatible build by rebuilding from this source.
Source: https://github.com/mono/taglib-sharp.

### Magick.NET 15.1.1 and ImageMagick (Arctolite Photos)
**Magick.NET** (Magick.NET-Q8-AnyCPU), © Dirk Lemstra, **Apache License 2.0** (https://github.com/dlemstra/Magick.NET), and
**ImageMagick**, © ImageMagick Studio LLC, under the **ImageMagick License** (https://imagemagick.org/script/license.php).
The native ImageMagick library, with the format libraries it is built with (for HEIC/AVIF, JPEG XL and camera RAW, among others,
each under its own license as listed in Magick.NET's notices), ships in Arctolite.exe for Arctolite Photos.

### SkiaSharp 4.159.0 and Skia (animated WebP in Arctolite Photos)
**SkiaSharp**, © Microsoft Corporation, MIT License (https://github.com/mono/SkiaSharp), and the **Skia** graphics library it wraps,
© Google LLC, BSD 3-Clause License (https://skia.org), including **libwebp**, © Google Inc., BSD 3-Clause License
(https://chromium.googlesource.com/webm/libwebp).

### AvalonEdit 6.3.1.120 (Arctolite Notes)
© AvalonEdit contributors (originally the SharpDevelop team), **MIT License** (https://github.com/icsharpcode/AvalonEdit).

### ZXing.Net 0.16.10 (Arctolite Camera and Arctolite AI)
© Michael Jahn and the ZXing authors, **Apache License 2.0** (https://github.com/micjahn/ZXing.Net). Referenced by Arctolite for
Arctolite Camera's scanner and, since 2.2.0, by `Arctolite.Core` too, where Arctolite AI's QR code tool uses it to make QR codes.

### MailKit 4.18.2 and MimeKit 4.18.2 (Arctolite Mail)
© .NET Foundation and Contributors (Jeffrey Stedfast), **MIT License** (https://github.com/jstedfast/MailKit, https://github.com/jstedfast/MimeKit).

### AvaloniaEdit 12.0.0 (Arctolite Notes and Mail for Mac)
© the AvalonEdit and AvaloniaEdit contributors, **MIT License** (https://github.com/AvaloniaUI/AvaloniaEdit).

### BouncyCastle (BouncyCastle.Cryptography 2.7.0, used by MimeKit)
© The Legion of the Bouncy Castle Inc., **MIT License** (https://www.bouncycastle.org/licence.html).

### PdfPig 0.1.16 (UglyToad.PdfPig, Arctolite Reader, Arctolite AI and Arctolite Translate)
© UglyToad and the PdfPig contributors, **Apache License 2.0** (https://github.com/UglyToad/PdfPig). Reads PDF text and outlines for search and contents,
the text of PDFs Arctolite AI reads, and the text blocks (with positions) of PDFs Arctolite Translate translates, writing the translated PDF.
Translated PDFs embed a Windows TrueType font installed on the PC (e.g. Arial), as Windows' font licences allow for documents.

### DocumentFormat.OpenXml 3.5.1 (Open XML SDK: Arctolite Notes' Word export and Arctolite Translate)
© .NET Foundation and Contributors, **MIT License** (https://github.com/dotnet/Open-XML-SDK). Includes DocumentFormat.OpenXml.Framework
(same licence). Writes Notes' Word exports, and reads and writes Word (.docx) documents for document translation.

### ZstdSharp.Port 0.8.8 (Arctolite AI)
© Oleg Stepanischev and contributors, **MIT License** (https://github.com/oleg-st/ZstdSharp), a managed port of Zstandard
(© Meta Platforms, BSD licence). Decompresses the offline Wikipedia's (Kiwix ZIM) article clusters.

### SharpCompress 0.50.12 (Arctolite Files and Arctolite Reader)
© Adam Hathcock and contributors, **MIT License** (https://github.com/adamhathcock/sharpcompress). Reads 7z, RAR and tar
(gz, bz2, xz) archives so they can be browsed like folders and extracted; zips use .NET's own System.IO.Compression. Also reads comic book archives in Arctolite Reader (CBR, CB7, CBT). Decompression only; RAR files are read, never made.

### sherpa-onnx 2.0.3 managed wrapper (org.k2fsa.sherpa.onnx, Natural HD voices 3.7, Accurate speech recognition 3.10)
© Xiaomi Corporation and the Next-gen Kaldi team, **Apache License 2.0** (https://github.com/k2-fsa/sherpa-onnx). Only the managed
wrapper (sherpa-onnx.dll) ships in Arctolite.exe; its native part is downloaded on first use (see *Downloaded at run time* below).

### SharpZipLib 1.4.2 (Natural HD voices, 3.7)
© ICSharpCode and contributors, **MIT License** (https://github.com/icsharpcode/SharpZipLib). Reads the bzip2 of the speech
recognition packages (the tar itself is read by .NET's System.Formats.Tar).

### AngleSharp 1.11.0 (Arctolite AI, Arctolite Browser's Reader view)
© AngleSharp contributors, **MIT License** (https://github.com/AngleSharp/AngleSharp). Parses web pages so their readable text can be extracted.

### Microsoft.Data.Sqlite 11.0.0, SQLitePCLRaw 3.0.5 and SQLite (Arctolite AI; Arctolite Browser's import from Chrome, Edge and Firefox)
**Microsoft.Data.Sqlite**, © .NET Foundation and Contributors, **MIT License** (https://github.com/dotnet/efcore).
**SQLitePCLRaw** (bundle_e_sqlite3, core, provider and the bundled native `e_sqlite3` library), © Zumero LLC (Eric Sink),
**Apache License 2.0** (https://github.com/ericsink/SQLitePCL.raw). **SQLite** itself is in the **public domain** (https://sqlite.org/copyright.html).
Arctolite AI keeps its chats, caches and documents in one SQLite file with FTS5 full-text search. Since 2.4, Arctolite Bible keeps each
downloaded translation in a SQLite file with a full-text index, and Arctolite Messages reads a copy of Phone Link's SQLite message store with it.

### System.Security.Cryptography.ProtectedData 10.0.15 and System.Management 10.0.0
© .NET Foundation and Contributors, **MIT License** (https://github.com/dotnet/runtime).

### Microsoft Edge WebView2 1.0.4370.26 (Arctolite Browser, Reader, Mail, News, Weather radar, Maps, Translate)
The **Microsoft.Web.WebView2** SDK, © Microsoft Corporation (BSD-style license, https://www.nuget.org/packages/Microsoft.Web.WebView2/),
and the WebView2 Runtime that's part of Windows.

### Inter
The Inter font, © The Inter Project Authors (Rasmus Andersson), SIL Open Font License 1.1 — see `src/ArctoliteLaunch/Fonts/Inter-LICENSE.txt`.

### Leaflet 1.9.4 (Arctolite Weather's radar map)
© Volodymyr Agafonkin and CloudMade, **BSD 2-Clause License** (https://leafletjs.com). Not bundled on Windows: loaded at run time from unpkg.com
when you open the radar map. Arctolite Weather for Mac (1.2 and later) has it inside, unchanged, with its licence (`mac/Apps/Weather/leaflet/LICENSE.txt`).

### MapLibre GL JS 5.24.1 (Arctolite Maps' OpenStreetMap and offline map)
© MapLibre contributors, © Mapbox, **BSD 3-Clause License** — see `assets/maplibre/LICENSE.txt` (bundled in Arctolite.exe).
`maplibre-gl.js` and `maplibre-gl.css` from the npm tarball `maplibre-gl-5.24.1.tgz` (integrity
`sha512-HyiYBwtsbk3L1n1EPLJHWqdoyMiF80n7tEYXFZyu2m1TjvaNx6KMLiFeDdmszt1/mq2zvsR1TJuX/NMu5BonXQ==` checked);
SHA-256 `maplibre-gl.js` a9c9e2aa36d4d5b63b131f27c1272f1a28883eeecc0eddd1e0dbfae4033bc7c9,
`maplibre-gl.css` ab1e70d59ec40465bae7e7030da2f3ccf28133fd502e62bd598eefbadfd7a732.

## Downloaded at run time (Arctolite AI)

Arctolite AI doesn't include an AI model or AI runtime. When they're needed (Gemma 3 1B on first start, every other model and voice only
when you choose it) it downloads them, as separate files, into `%LOCALAPPDATA%\Arctolite\AI`, each pinned by size and SHA-256. They keep
their own licenses and terms:

| Component | From | License |
|---|---|---|
| **llama.cpp** `llama-server`, build b13002 (CPU or Vulkan build for x64 / ARM64), © the ggml authors | github.com/ggml-org/llama.cpp releases | **MIT License** (https://github.com/ggml-org/llama.cpp/blob/master/LICENSE); its license file is kept beside the program |
| **Gemma 3 1B Instruct**, GGUF Q4_K_M (`gemma-3-1b-it-Q4_K_M.gguf`, 806 MB), by Google | huggingface.co/ggml-org/gemma-3-1b-it-GGUF | **Gemma Terms of Use** (https://ai.google.dev/gemma/terms) and **Gemma Prohibited Use Policy** (https://ai.google.dev/gemma/prohibited_use_policy). The setup sheet shows the terms before downloading; by downloading, the user agrees to them. Gemma is provided under and subject to these terms |
| **Gemma 3 4B Instruct**, GGUF Q4_K_M (`gemma-3-4b-it-Q4_K_M.gguf`, 2.5 GB) and its vision projector (`mmproj-model-f16.gguf`, 851 MB), by Google | huggingface.co/ggml-org/gemma-3-4b-it-GGUF | **Gemma Terms of Use** and **Gemma Prohibited Use Policy**, as for Gemma 3 1B; the terms are shown before downloading |
| **Qwen3 4B Instruct 2507**, GGUF Q4_K_M (`Qwen3-4B-Instruct-2507-Q4_K_M.gguf`, 2.5 GB), by the Qwen team (Alibaba Cloud) | huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF | **Apache License 2.0** (https://www.apache.org/licenses/LICENSE-2.0), per the Qwen model card; GGUF conversion by Unsloth |
| **Qwen3 4B Thinking 2507**, GGUF Q4_K_M (`Qwen3-4B-Thinking-2507-Q4_K_M.gguf`, 2.5 GB), by the Qwen team (Alibaba Cloud) | huggingface.co/unsloth/Qwen3-4B-Thinking-2507-GGUF | **Apache License 2.0**, per the Qwen model card; GGUF conversion by Unsloth |
| **Qwen3 1.7B**, GGUF Q4_K_M (`Qwen3-1.7B-Q4_K_M.gguf`, 1.3 GB), by the Qwen team (Alibaba Cloud) | huggingface.co/ggml-org/Qwen3-1.7B-GGUF | **Apache License 2.0**, per the Qwen model card |
| **More models** (3.1): Gemma 3 270M, 12B and 27B (with vision parts) by Google; Llama 3.2 1B/3B and Llama 3.1 8B Instruct by Meta; Hermes 3 (Llama 3.2 3B, Llama 3.1 8B) by Nous Research; Qwen2.5 0.5B/1.5B/3B/7B/14B/32B Instruct, Qwen3 0.6B/8B/14B and Qwen3 30B-A3B Instruct/Thinking 2507 by the Qwen team; SmolLM2 135M/360M/1.7B Instruct and SmolLM3 3B by Hugging Face; Granite 3.3 2B/8B Instruct and Granite 4.0 350M/1B/Micro/H Micro/H Tiny/H Small by IBM; Phi-3.5 Mini, Phi-4 Mini and Phi-4 by Microsoft; Mistral 7B Instruct v0.3, Ministral 3 3B/8B/14B and Mistral Small 3.2 24B (with vision part) by Mistral AI; DeepSeek R1 Distill Qwen 1.5B/7B and R1 0528 Qwen3 8B by DeepSeek; OLMo 2 1B/7B Instruct by Ai2; Falcon3 1B/3B/7B Instruct by TII; EXAONE 3.5 2.4B and 4.0 1.2B by LG AI Research; gpt-oss 20B by OpenAI. GGUF files (Q4_K_M, Q8_0 for the tiniest, MXFP4 for gpt-oss), each pinned by size and SHA-256 | huggingface.co: ggml-org, the makers' own repos (ibm-granite, HuggingFaceTB, Qwen, microsoft, mistralai, allenai, tiiuae, LGAI-EXAONE, NousResearch), bartowski and unsloth | Each under its own licence, shown with a link on its card before downloading: **Gemma Terms of Use**; **Llama 3.2 / 3.1 Community License** (Llama and Hermes); **Apache License 2.0** (Qwen except Qwen2.5 3B, SmolLM, Granite, Mistral, OLMo, gpt-oss); **MIT** (Phi, DeepSeek R1 distills); **Qwen Research License** for Qwen2.5 3B and the **EXAONE AI Model License** for EXAONE, which are **non-commercial**; **TII Falcon License 2.0** (Falcon3). None is included in Arctolite |
| **Offline Wikipedia** (3.1, optional): Kiwix ZIM files `wikipedia_en_top_mini`, `wikipedia_en-simple_all_mini`, `wikipedia_en_top1m_mini` or `wikipedia_en_all_mini` | download.kiwix.org (and the mirrors it redirects to), checked against Kiwix's own `.sha256` files | Wikipedia text **CC BY-SA 4.0** (https://creativecommons.org/licenses/by-sa/4.0/), packaged by Kiwix (openZIM); answers cite it as "Offline Wikipedia". Arctolite reads the ZIM files with its own code (no Kiwix software is used) and isn't affiliated with Kiwix or the Wikimedia Foundation; Wikipedia is a trademark of the Wikimedia Foundation |
| **Places pack** (3.1, optional): GeoNames `cities15000.zip` and `admin1CodesASCII.txt` | download.geonames.org | **CC BY 4.0** (https://creativecommons.org/licenses/by/4.0/), credited on answers that use it: "Places: GeoNames" |
| **Python 3.12.10** Windows embeddable package (`python-3.12.10-embed-amd64.zip` / `-arm64.zip`, 11 MB), © Python Software Foundation — downloaded only when you choose to run a Python code block (3.5), into `%LOCALAPPDATA%\Arctolite\AI\python` | www.python.org/ftp/python/3.12.10 | **PSF License Agreement for Python** (https://docs.python.org/3/license.html), with the third-party licences listed there (its own `LICENSE.txt` is kept in the package) |
| **Vosk** 0.3.45 for Windows x64 (speech recognition), © Alpha Cephei Inc. | github.com/alphacep/vosk-api releases | **Apache License 2.0** (https://github.com/alphacep/vosk-api) |
| **vosk-model-small-en-us-0.15** (English speech model), © Alpha Cephei Inc. | alphacephei.com/vosk/models | **Apache License 2.0** (as listed on https://alphacephei.com/vosk/models) |
| **Piper** 2023.11.14-2 for Windows x64 (text to speech), © Michael Hansen / Rhasspy contributors, with espeak-ng data and ONNX Runtime | github.com/rhasspy/piper releases | **MIT License** (https://github.com/rhasspy/piper); espeak-ng is **GPL-3.0** and ONNX Runtime is **MIT**, as distributed in Piper's own release |
| Piper voices, pinned to rhasspy/piper-voices revision `b4e358ff` (October 2026): since 3.1, **63 voices in 29 languages**, shared by Arctolite AI, Bible and Translate (the voice picker plays samples streamed from the same repository) | huggingface.co/rhasspy/piper-voices | Each voice under the licence its model card states, shown beside it in the voice picker: |
| Piper voice **en_US-ljspeech-medium** ("Linda", the default) | same | Trained on the LJ Speech dataset (LibriVox recordings): **public domain** |
| Piper voices **en_US-kristin-medium**, **en_US-norman-medium**, **en_US-john-medium** ("Kristin", "Norman", "John") and **en_GB-cori-medium** ("Cori") | same | Trained on LibriVox recordings: **public domain**, per their model cards |
| Piper voice **en_US-lessac-medium** ("Lessac") | same | Trained on the Blizzard 2013 Lessac data, under that data's **research licence** (https://www.cstr.ed.ac.uk/projects/blizzard/2013/lessac_blizzard2013/license.html): **research use only** |
| Piper voice **en_US-amy-medium** ("Amy") | same | Fine-tuned from the Lessac voice, so treated as **non-commercial / research only** |
| Piper voice **en_US-ryan-medium** ("Ryan") | same | Trained on RyanSpeech: **CC BY-NC-SA 4.0** (non-commercial) |
| Piper voices **en_US-ljspeech-high**, **en_GB-cori-high** and **en_US-bryce-medium** (3.1) | same | **Public domain**, per their model cards |
| Piper voices **sv_SE-nst-medium** (Swedish) and **el_GR-rapunzelina-medium** (Greek) (3.1) | same | **CC0** |
| Piper voice **en_US-lessac-high** (3.1) | same | As Lessac above: **research use only** |
| The other 3.1 voices: more English (Ryan in high quality, Joe, Hi-Fi Captain, LibriTTS-R, Alba, Northern English, and Jenny) and Arabic, Czech, Danish, Dutch, Finnish, French, German, Hindi, Hungarian, Indonesian, Italian, Norwegian, Polish, Portuguese, Romanian, Russian, Spanish, Swedish, Turkish, Ukrainian, Vietnamese and Chinese voices | same | **Personal use only**: most are fine-tuned from the Lessac voice (research licence), whatever their recordings' licence (CC0, CC BY, CC BY-SA, CC BY-NC-SA, Unlicense or not stated, as each model card says). **fr_FR-tom-medium** is **AGPL-3.0**; **hi_IN** voices are **CC BY-NC-SA 4.0**; **es_MX-claude-high** and **uk_UA-tetiana-high** are listed as Apache 2.0 by their model cards but are offered as personal use, as Arctolite can't confirm their training data |

| **sherpa-onnx 2.0.3** native runtime for Windows x64 or ARM64 (`org.k2fsa.sherpa.onnx.runtime.win-x64` / `win-arm64` NuGet packages; only `sherpa-onnx-c-api.dll` and `onnxruntime.dll` are kept), 3.7 | nuget.org (pinned size and SHA-256) | sherpa-onnx: **Apache 2.0**; ONNX Runtime: **MIT** (© Microsoft) |
| **Kokoro-82M** v1.0 as packaged by sherpa-onnx (`kokoro-multi-lang-v1_0`, six files, 366,097,081 bytes, each pinned by SHA-256; model.onnx `b40f62b1…da11`): 28 English "Natural HD" voices (20 American, 8 British), 3.7 | huggingface.co/csukuangfj/kokoro-multi-lang-v1_0 at revision 8da34122 (since 3.22.4) | Model and voices: **Apache 2.0** (© hexgrad, https://huggingface.co/hexgrad/Kokoro-82M; the package's own LICENSE file). The English lexicons come with the package (sherpa-onnx, Apache 2.0, derived from hexgrad's misaki, Apache 2.0). The package also holds **espeak-ng data (GPL-3.0)** and Chinese text rules: Arctolite doesn't download them, and sherpa-onnx 2 doesn't use espeak-ng at all (it was dropped in 2.0) |
| Kokoro sample `samples/af_heart_0.wav` (Heart), streamed to play before the download | huggingface.co/hexgrad/Kokoro-82M, revision `f3ff3571` | **Apache 2.0** |
| **Silero VAD** v5 (`silero_vad.onnx`, 643,854 bytes, SHA-256 `9e2449e1…1fd6`) as published by sherpa-onnx: finds speech and pauses for Accurate speech recognition, 3.10 | github.com/k2-fsa/sherpa-onnx releases (asr-models) | **MIT** (© Silero Team, https://github.com/snakers4/silero-vad) |
| **NVIDIA Parakeet TDT-CTC 110M** (English) as exported by sherpa-onnx, int8 (`sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8.tar.bz2`, 108,035,095 bytes, SHA-256 `f628312e…cfe9b`): Accurate speech recognition, the default, 3.10 | github.com/k2-fsa/sherpa-onnx releases (asr-models) | **CC-BY-4.0** (© NVIDIA, https://huggingface.co/nvidia/parakeet-tdt_ctc-110m). Converted to ONNX and quantised by the sherpa-onnx project; Arctolite keeps the encoder, decoder, joiner and tokens unchanged |
| **NVIDIA Parakeet TDT 0.6B v2** (English) as exported by sherpa-onnx, int8 (`sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8`, four files, 661,190,513 bytes, each pinned by SHA-256): optional Accurate model, 3.10 | huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8 at revision 1ab93235 (since 3.22.5) | **CC-BY-4.0** (© NVIDIA, https://huggingface.co/nvidia/parakeet-tdt-0.6b-v2). Converted to ONNX and quantised by the sherpa-onnx project |
| **OpenAI Whisper small.en** as exported by sherpa-onnx (`sherpa-onnx-whisper-small.en.tar.bz2`, 635,693,775 bytes, SHA-256 `0cdba2b8…a9a`; only the int8 encoder, decoder and tokens are kept): optional Accurate model, 3.10 | github.com/k2-fsa/sherpa-onnx releases (asr-models) | **MIT** (© OpenAI, https://github.com/openai/whisper) |

Voices marked research or personal use don't allow commercial use: they're meant for reading aloud for yourself. The public-domain and CC0
voices can be used for anything. **en_GB-alan-medium** stays withdrawn (its recordings are all rights reserved)
(fine-tuned from Lessac; its recordings' terms are those of its dataset). Windows' own voices, the default for reading aloud, are part of
Windows and aren't downloaded; Windows 11's *Natural* Narrator voices aren't available to apps. Check each voice's `MODEL_CARD` on Hugging
Face for the current terms.

**Optional search tools, not included and never downloaded by Arctolite:** if you install them yourself and switch them on in
Arctolite AI's settings, it runs them as separate programs. **DonSeTch** (https://github.com/dondai44423/donsetch) is licensed under the
**GNU AGPL-3.0** and can drive a headless browser; **websearch** by xynehq (https://github.com/xynehq/websearch) is **MIT**-licensed
(per its `Cargo.toml`).

## Downloaded at run time (Arctolite Translate)

Arctolite Translate doesn't include a translation engine, translation models or speech models. They're downloaded only when you choose a
language, into `%LOCALAPPDATA%\Arctolite\Translate`, each checked before it's used. Arctolite Translate isn't made by or affiliated with
Mozilla; Firefox is a trademark of the Mozilla Foundation.

| Component | From | License |
|---|---|---|
| **bergamot-translator** v0.6.0 compiled to WebAssembly (`bergamot-translator.wasm`), © Mozilla and the Bergamot project contributors | Mozilla's Remote Settings collection `translations-wasm` (firefox.settings.services.mozilla.com, files from firefox-settings-attachments.cdn.mozilla.net), record version 3.0, pinned by SHA-256 | **Mozilla Public License 2.0** (https://www.mozilla.org/MPL/2.0/; source: https://github.com/mozilla/bergamot-translator) |
| Its JavaScript loader, `bergamot-translator.js`, from **Firefox 143**'s source (`toolkit/components/translations/bergamot-translator/`), © Mozilla | raw.githubusercontent.com/mozilla-firefox/firefox at a fixed commit, or hg-edge.mozilla.org (`FIREFOX_143_0_RELEASE`), pinned by SHA-256 | **Mozilla Public License 2.0**. Used unmodified as a separate file, so the MPL's file-level terms are met by pointing to that source |
| **Mozilla's translation models** (one model, vocabulary and lexical files per language and direction, to and from English) | Mozilla's Remote Settings collection `translations-models`, the release-channel records Firefox 143 uses; each file checked against the SHA-256 and size in its record | **Mozilla Public License 2.0**, as published in mozilla/firefox-translations-models (https://github.com/mozilla/firefox-translations-models) |
| **Vosk** (the speech engine) | Arctolite AI's download (see above); Arctolite Translate uses the same engine on x64 PCs | **Apache License 2.0** |
| **Vosk small speech models** for conversation mode, © Alpha Cephei Inc. and the models' authors, pinned by size and SHA-256: Catalan `vosk-model-small-ca-0.4`, Chinese `vosk-model-small-cn-0.22`, German `vosk-model-small-de-0.15`, Spanish `vosk-model-small-es-0.42`, Persian `vosk-model-small-fa-0.42`, French `vosk-model-small-fr-0.22`, Hindi `vosk-model-small-hi-0.22`, Italian `vosk-model-small-it-0.22`, Japanese `vosk-model-small-ja-0.22`, Korean `vosk-model-small-ko-0.22`, Dutch `vosk-model-small-nl-0.22`, Polish `vosk-model-small-pl-0.22`, Portuguese `vosk-model-small-pt-0.3`, Russian `vosk-model-small-ru-0.22`, Turkish `vosk-model-small-tr-0.3`, Ukrainian `vosk-model-small-uk-v3-small`, Vietnamese `vosk-model-small-vn-0.4` | alphacephei.com/vosk/models | **Apache License 2.0**, as listed on https://alphacephei.com/vosk/models |
| **Vosk small Czech model** `vosk-model-small-cs-0.4-rhasspy` | alphacephei.com/vosk/models | **MIT License**, as listed on https://alphacephei.com/vosk/models |

English speech uses Arctolite AI's `vosk-model-small-en-us-0.15` (above). Speaking uses Windows' own voices or, since 3.1, the natural Piper
voices you download (see *Downloaded at run time (Arctolite AI)* above for their licences); photos are read with Windows' own text recognition. Machine translation makes mistakes.

## Downloaded at run time (Arctolite Bible)

Arctolite Bible includes no Bible text. Each translation is downloaded the first time you choose it from the **open-bibles** collection
(https://github.com/seven1m/open-bibles), at commit `3c3298f0e12b14f279c3080851e07745d8403d0a`, refused
unless its SHA-256 matches the one built into the app, and converted into a local SQLite file. The texts' status:

| Translation | File | Status |
|---|---|---|
| **King James Version** (1769 Oxford text) | `eng-kjv.osis.xml` | **Public domain**, except in the United Kingdom, where the rights in the Authorized Version are vested in the Crown and administered under **Crown letters patent** (by Cambridge University Press as the King's Printer) |
| **World English Bible** | `eng-web.usfx.xml` | **Public domain**; "World English Bible" is a **trademark of eBible.org** (the name is used only to identify the unmodified text) |
| **Berean Standard Bible** | `eng-bsb.usfx.xml` | **Public domain**, dedicated by the Berean Bible translators in April 2023 |
| **American Standard Version** (1901) | `eng-asv.zefania.xml` | **Public domain** |
| **Reina-Valera 1909** | `spa-rv1909.usfx.xml` | **Public domain** |
| **Lutherbibel 1912** | `deu-luther1912.osis.xml` | **Public domain** |
| **Almeida Revista e Corrigida** (1911) | `por-arc1911.usfx.xml` | **Public domain** (1911 text) |

Since 2.5 more translations come from the same open-bibles commit (BBE, Darby, Douay-Rheims 1899, WEB British Edition, Open English
Bible US/Commonwealth, and the Chinese Union, Czech Kralická, Danish, Dutch Statenvertaling, Finnish, Hungarian Károli, Italian Riveduta,
Japanese Kougo, Korean, Clementine Vulgate, Norwegian, Polish Gdańska, Romanian Cornilescu, Russian Synodal, Swahili, Swedish, Tagalog and
Vietnamese Cadman texts, all public domain per that collection); from **scrollmapper/bible_databases** (https://github.com/scrollmapper/bible_databases,
MIT-licensed packaging of CrossWire modules) at commit `59b18c5af5845728c275d5b7178ad0d024172b1f` (Young's Literal, Webster, Geneva 1599,
Rotherham, New Heart English Bible, JPS 1917, Tyndale, Noyes, Twentieth Century NT, Elberfelder 1905 — all **public domain**); and from
eBible.org's USFX packages as captured by the **Internet Archive** (dated `id_` snapshots): **Louis Segond 1910** (public domain) and the
**Literal Standard Version** (© 2020 Covenant Press, **CC BY-SA 4.0**, https://creativecommons.org/licenses/by-sa/4.0/ — shown unmodified,
with its licence in the reader). Every file is pinned by SHA-256.

The **ESV** is never downloaded: with a key the reader creates at api.esv.org, chapters are read on demand from Crossway's ESV API
under its terms (non-commercial use, at most 500 verses kept, in memory only). "Scripture quotations are from the ESV® Bible (The Holy
Bible, English Standard Version®), © 2001 by Crossway, a publishing ministry of Good News Publishers. Used by permission. All rights
reserved." NKJV, NIV, NLT, NASB, CSB, NET, NRSVue, AMP and The Message are only linked to (BibleGateway, YouVersion), never fetched.

The Verse of the Day rotation, the reading plans and the book names are Arctolite's own.

**Your own EPUB (3.1):** a Bible you import from an EPUB (for example one you bought) is read on your PC and kept only there, for your own
use; Arctolite never uploads or shares it, and its text stays under its publisher's copyright and the terms you bought it under. EPUBs with
DRM aren't read. Reading aloud can use the natural Piper voices listed under Arctolite AI above.

## Built-in data and methods (Arctolite Almanac, Calendar, AI, Edges)

- **Arctolite AI**'s offline tools use built-in data written for Arctolite: the periodic table (IUPAC standard atomic weights, abridged),
  and coordinates of US states, Canadian provinces, Australian states, the UK's nations, about 250 cities and most countries' capitals
  (public facts). Eclipses, sunrise and the moon use the Almanac's methods below.
- **Arctolite Almanac**'s eclipse regions and paths of totality and annularity for 2021–2050 come from NASA's eclipse tables:
  *"Eclipse Predictions by Fred Espenak, NASA's GSFC"* (https://eclipse.gsfc.nasa.gov). NASA material isn't copyrighted, but NASA's name
  may not be used to imply endorsement; Arctolite isn't affiliated with NASA.
- The Almanac and Calendar's photographic moon is drawn from NASA's **CGI Moon Kit** (NASA's Scientific Visualization Studio,
  https://svs.gsfc.nasa.gov/4720; Ernie Wright; data from the Lunar Reconnaissance Orbiter Camera and Lunar Orbiter Laser
  Altimeter teams): the LRO colour map (`lroc_color_poles_2k.tif`, re-saved as a 2048 × 1024 JPEG) and the 8-bit elevation map
  (`ldem_3_8bit.jpg`), embedded from `assets/moon`. Public domain; credit NASA's Scientific Visualization Studio.
- Its astronomy follows the methods in Jean Meeus, *Astronomical Algorithms* (2nd ed., Willmann-Bell, 1998) and Paul Schlyter's
  *How to compute planetary positions*, written as Arctolite's own code; the meteor shower list follows the International Meteor
  Organization's working list. The tests compare its results with values published by JPL Horizons, the U.S. Naval Observatory and NASA.
- **Arctolite Calendar**'s Sky & Earth layers (3.1) use the Almanac's methods for the Moon, Sun, planets, eclipses, meteor showers and
  seasons; holidays for the US, UK, Canada, Australia, Germany, France, Spain, Mexico and India are Arctolite's own rules from the public
  laws and calendars (Easter by the Gregorian computus); the **Zambretti** forecaster is Arctolite's own implementation of Negretti &
  Zambra's 1915 barometer forecasting method (public domain).
- **Arctolite Edges**' gesture recogniser is Arctolite's own implementation of the **$P point-cloud recogniser** described by Radu-Daniel Vatavu,
  Lisa Anthony and Jacob O. Wobbrock (*Gestures as Point Clouds: A $P Recognizer for User Interface Prototypes*, ICMI 2012).
- **Arctolite Whiteboard for Mac** reads and writes ink in Microsoft's Ink Serialized Format and draws and erases it as Windows does
  (`mac/Apps/Whiteboard/Isf.cs` and `Ink.cs`), ported from **WPF** (https://github.com/dotnet/wpf), © .NET Foundation and Contributors,
  under the **MIT License**, whose text is the same as in `LICENSE` with that copyright line.

## Web services

Arctolite has no server of its own and sends no telemetry. These services are contacted only for the features named, and only when you use them.

| Service | Used by | For | Terms |
|---|---|---|---|
| **open.er-api.com** (ExchangeRate-API open access) | Launcher search, Arctolite Calculator | Daily currency exchange rates (no key, nothing personal sent) | Rates by ExchangeRate-API, https://www.exchangerate-api.com/terms |
| **Open-Meteo** (api.open-meteo.com, air-quality-api.open-meteo.com, geocoding-api.open-meteo.com) | Arctolite Weather, the Weather widget | Forecasts, air quality and city search | Data **CC BY 4.0**, credited in the app: "Weather data by Open-Meteo.com", https://open-meteo.com/en/licence |
| **RainViewer** (api.rainviewer.com, tilecache.rainviewer.com) | Arctolite Weather | Precipitation radar | Credited in the app, https://www.rainviewer.com/api.html |
| **OpenStreetMap / CARTO** (basemaps.cartocdn.com) | Arctolite Weather | Map tiles under the radar | © OpenStreetMap contributors (ODbL), © CARTO, credited in the app |
| **OpenFreeMap** (tiles.openfreemap.org) | Arctolite Maps | OpenStreetMap vector tiles, map styles (Liberty, Dark), fonts (Noto Sans, OFL) and icons for the OpenStreetMap map, and **offline area downloads** | No key, no account, no cookies. Offline downloads follow its terms (https://openfreemap.org/tos/): each download is started by the user, at most 3,000 tiles and 50 MB, at most 4 parallel requests, with the User-Agent `ArctoliteMaps/3.5 (…)`. Map data © OpenMapTiles, © OpenStreetMap contributors (ODbL), credited on the map |
| **Overpass API** (overpass-api.de) | Arctolite Maps | Nearby search (food, coffee, groceries, fuel, pharmacy, ATM…) with opening hours | Public instance, no key. Its usage policy asks for well under ~10,000 requests a day per user: Maps sends one request at a time, at most one every 5 seconds, only when you search, with the User-Agent `ArctoliteMaps/3.5 (…)`, and keeps answers for an hour. Data © OpenStreetMap contributors (ODbL), credited in the app |
| **Nominatim** (nominatim.openstreetmap.org) | Arctolite Weather, the Weather widget | Fallback city search | OSM Nominatim usage policy |
| **Nominatim** (nominatim.openstreetmap.org) | Arctolite Maps for Mac | Searching addresses and "Look up the address" on the OpenStreetMap map, **only when you switch it on**, once per press of Return, at most one request a second, answers kept for a day; another server can be set | OSM Nominatim usage policy; © OpenStreetMap contributors (ODbL), credited in the app |
| **routing.openstreetmap.de** (OSRM, run by FOSSGIS e.V.) | Arctolite Maps for Mac | Routes drawn on the OpenStreetMap map, **only when you switch it on**; at most one request a second; another server can be set | FOSSGIS' terms of use; © OpenStreetMap contributors (ODbL), credited in the app with a link to report mistakes in the map |
| **MeteoAlarm** (feeds.meteoalarm.org) | Arctolite Weather for Mac | Official weather warnings for 38 European countries; one feed per country, no place sent | **CC BY 4.0**, credited in the app |
| **Bright Sky** (api.brightsky.dev, data by Deutscher Wetterdienst) and **MET Norway** (api.met.no) | Arctolite Weather for Mac | Official weather warnings for Germany and Norway, by coordinates | **CC BY 4.0**, credited in the app |
| **ipwho.is, ipapi.co, api.bigdatacloud.net** | Arctolite Weather, the Weather widget | Rough location from your connection; place name for precise location | Each provider's terms |
| **unpkg.com** | Arctolite Weather | Loads Leaflet for the radar map | — |
| **OpenSubtitles API** (api.opensubtitles.com) | Arctolite Player | Subtitle search and download, with **your own** API key and optional account | https://www.opensubtitles.com |
| **Wikipedia API** (en.wikipedia.org) and **Wikimedia Commons** pictures (upload/thumb.wikimedia.org) | Arctolite Player | Library years and pictures, **only when you switch on** *Look up years and pictures on Wikipedia*; sends titles only, one request a second at most, cached on the PC; only freely licensed pictures (`pilicense=free`) | Text CC BY-SA 4.0; each picture keeps its own free licence on Commons (https://commons.wikimedia.org); Wikipedia is a trademark of the Wikimedia Foundation, which isn't affiliated with Arctolite |
| **DuckDuckGo** (duckduckgo.com, in your browser) | Arctolite Player | *Search the web for subtitles* opens a search for the video's name in your default browser; nothing is sent by Arctolite itself | https://duckduckgo.com/terms |
| **Google Translate** (translate.goog proxy, translate.googleapis.com) | Arctolite Browser | Translating pages and selected text | Google's terms of service |
| **Search suggestions** (suggestqueries.google.com, api.bing.com, duckduckgo.com/ac, search.brave.com/api/suggest) | Arctolite Browser | Suggestions as you type in the address bar, from the search engine you chose, **only when you switch on** *Search suggestions* (off by default); what you type is sent to that engine, never from private tabs; answers are kept in memory and requests wait until you pause typing | Each engine's terms of service |
| **Google Calendar public holiday feeds** (calendar.google.com) | Arctolite Calendar | Holiday calendars you subscribe to | Google's terms of service |
| **Google / Microsoft sign-in** (accounts.google.com, oauth2.googleapis.com, login.microsoftonline.com) | Arctolite Mail | Optional OAuth sign-in with **your own** client ID | Google / Microsoft terms |
| **Google, DuckDuckGo (html.duckduckgo.com), Bing, Brave Search, Startpage, Yahoo, Yandex** | Arctolite AI (web search on) | Your question as a search; their ordinary result pages are read like a browser would, with no JavaScript. Pages with a CAPTCHA or bot check are skipped, never bypassed | Each search site's terms of service |
| **Result pages** (any site) | Arctolite AI (web search on) | Downloading the top results to read their text | Each site's terms |
| **github.com, huggingface.co, alphacephei.com, nuget.org** | Arctolite AI | Downloads of llama.cpp, the models you pick, Vosk and its model, Piper and its voices, sherpa-onnx and the Kokoro HD voices | See *Downloaded at run time* above |
| **aka.ms / download.visualstudio.microsoft.com** (Microsoft) | Arctolite AI | Only when you tap **Install it** because llama.cpp needs the **Microsoft Visual C++ Redistributable**: Microsoft's official `vc_redist.x64.exe` / `vc_redist.arm64.exe` is downloaded to a temporary folder, its Authenticode signature (Microsoft Corporation) is checked, and it runs with Windows' permission prompt. Not included in Arctolite | Microsoft Visual C++ Redistributable license terms (shown by its installer) |
| **download.kiwix.org** (and its mirrors), **download.geonames.org** | Arctolite AI | The offline Wikipedia and places pack, only when you download them in *Settings › Offline features* | See *Downloaded at run time* above |
| **Windows online speech recognition** (Microsoft) | Arctolite AI on ARM64 | Dictation, when you use the microphone (the wake phrase uses on-device recognition) | Microsoft's privacy statement |
| Ad-blocking filter lists (EasyList, EasyPrivacy: GPLv3 / CC BY-SA 3.0; Peter Lowe's list) | Arctolite Browser | Built-in ad blocker; downloaded at run time, not included | Each list's license |
| **GitHub** (api.github.com latest release) | Arctolite's update check (*Settings › Advanced*, off unless you turn it on) | The newest Arctolite release's tag, to tell you a newer `Arctolite.exe` exists. Read without signing in | GitHub's terms of service and API rate limits |
| **Google Maps** (www.google.com/maps) | Arctolite Maps | The map, search, directions, layers and Street View: **Google Maps' public website shown as it is** in WebView2, as a normal visitor would see it, using Google's documented Maps URLs (no API key). Google's cookie question is shown to you and never answered for you | **Google's Terms of Service** (https://policies.google.com/terms) and **Google Maps / Google Earth Additional Terms** (https://www.google.com/help/terms_maps/). Map data, imagery and Street View © Google and its data providers. Arctolite isn't affiliated with Google |
| **Apple iTunes Search API** (itunes.apple.com/search, /lookup) and **Apple Marketing Tools RSS** (rss.applemarketingtools.com), with the older iTunes top-podcasts feed (itunes.apple.com/<country>/rss) as a fallback | Arctolite Podcasts | Searching the Apple Podcasts directory and the top-shows charts for your country (only your search words and country are sent; no key) | Apple's terms for its public **iTunes Search API** and RSS feeds; chart and search data are provided by Apple. Podcast names, artwork and episodes belong to their creators |
| **Podcast hosts** (each show's own feed, artwork, chapter files and audio) | Arctolite Podcasts | Feeds you follow, refreshed when the app opens and hourly, and the episodes you play or download | Each podcast's own terms |
| **Mozilla Remote Settings** (firefox.settings.services.mozilla.com, firefox-settings-attachments.cdn.mozilla.net), **raw.githubusercontent.com** / **hg-edge.mozilla.org** | Arctolite Translate | The language list, the translation engine and its loader, and the models you download (requests name `ArctoliteTranslate/1.0`); your text is never sent | See *Downloaded at run time (Arctolite Translate)* above |
| **alphacephei.com** | Arctolite Translate; Arctolite Edges' dictation (x64) | Vosk speech models you download | See above |
| **Windows online speech recognition** (Microsoft) | Arctolite Translate's conversation mode and Arctolite Edges' dictation, when Windows speech recognition is used (always on ARM64) | Recognising what you say | Microsoft's privacy statement |
| **raw.githubusercontent.com** (seven1m/open-bibles, scrollmapper/bible_databases), **web.archive.org** (Internet Archive snapshots of eBible.org packages) | Arctolite Bible | The Bible texts you download | See *Downloaded at run time (Arctolite Bible)* above |
| **ESV API** (api.esv.org, Crossway) | Arctolite Bible, only with a key you add | The ESV chapters you open (the reference and your key are sent) | The ESV API's conditions of use (https://api.esv.org/); non-commercial use |
| **Open-Meteo geocoding** (geocoding-api.open-meteo.com) | Arctolite Almanac | Searching for a town to use as its place | As for Arctolite Weather above |
| **Open-Meteo** (archive-api.open-meteo.com, api.open-meteo.com) | Arctolite Calendar's *Weather history* layer and Sky & Earth panel (3.1) | Climate normals (1991–2020) for your place, and current pressure for the Zambretti forecast when the PC has no barometer; cached | Data **CC BY 4.0**, "Weather data by Open-Meteo.com", https://open-meteo.com/en/licence; historical data from ERA5 (Copernicus Climate Change Service) |
| **NOAA CO-OPS Tides & Currents** (api.tidesandcurrents.noaa.gov) | Arctolite Calendar's *Tides* layer (3.1) | The tide station list and high/low tide predictions for the nearest US station within 50 km; cached | U.S. Government work (NOAA National Ocean Service): **public domain**; NOAA's name may not be used to imply endorsement. Predictions aren't for navigation |
| **Nager.Date** (date.nager.at) | Arctolite Calendar's *Holidays* layer (3.1), for countries whose holidays aren't built in; cached for offline use | Your chosen country's public holidays | Free public API; project **MIT License** (https://github.com/nager/Nager.Date) |
| **huggingface.co** (rhasspy/piper-voices), **github.com** (Piper) | Arctolite Bible and Translate (3.1) | Natural voices you download, and their samples | See *Downloaded at run time (Arctolite AI)* above |
| **Microsoft Phone Link** (on this PC; not a web service) | Arctolite Messages | Messages reads a copy of Phone Link's local message and contact store (for an iPhone, whose texts Phone Link doesn't keep in a file, it reads Phone Link's window with UI Automation, read-only) and sends by operating Phone Link's window. **Unofficial:** Phone Link has no public API, and Arctolite isn't affiliated with, endorsed by or supported by Microsoft. Phone Link is a trademark of Microsoft | Microsoft's Phone Link terms between you, your phone and Microsoft |
| **Any linked site** | Arctolite Messages, **off by default** | Link previews (title and picture) for links in messages, only if you turn them on | Each site's terms |
| **rentry.co** (its documented API, https://github.com/radude/rentry: `/api/new`, `/api/edit`) | Arctolite Center's *Share* tile, only when you tap Share (after a one-time notice that pages are public) | The text you share, at the address you chose, with an edit code made on the PC (kept encrypted with DPAPI). No key or account. At most one request every 6 seconds and a one-minute pause after a rate-limit answer (rentry.co allows about 10 new pages a minute); wrong edit codes are never retried (three lock a page for an hour). paste.to, fluffle.cc and yaso.su were considered and are **not** contacted: none documents a way for apps to make a paste at a custom address, and paste.to's and yaso.su's robots.txt disallow programs | rentry.co's terms and API documentation; what you share is public to anyone with the address |
| **iOS Icon Gallery** (www.iosicongallery.com: /search/data.json, its icon pages; pictures from cdn.jim-nielsen.com) and **AppIcons.co** (appicons.co icon pages; pictures from Apple's App Store artwork server is*-ssl.mzstatic.com) | Change icon › *Find one online* and Settings › Icons › *iOS look* (launcher), only when you use them, after a one-time notice | iOS Icon Gallery's own public search list (loaded once, cached a week) to search by name, the previews and the one icon you pick; or either site shown as it is in an in-app WebView2 browser, where you search yourself and *Use this icon* downloads just that page's icon. Requests are at least 1.1 s apart, one at a time, cached, with the User-Agent `Arctolite/<version> (personal icon picker)`. No icon is bundled with Arctolite; chosen icons are saved only in the data folder (with their source, developer and designer) and are never part of backups | iosicongallery.com: no robots.txt or terms page (checked December 2026). appicons.co: robots.txt allows all; its terms (https://appicons.co/terms) say icons belong to their developers (no licence granted) and forbid overloading, scraping at scale and bypassing rate limits, so its search is only used by you in the in-app browser. **The icons belong to the apps' developers and designers (Apple's to Apple), for personal use only.** Neither site is affiliated with Arctolite |

### Arctolite AI's built-in tools and search sources

Arctolite AI 2.0's tools and focus modes use these keyless public services, only when a question needs them (and never with
*Never use the internet* on). Every request names Arctolite AI in its User-Agent; a service that asks it to slow down is left alone for a
while. Data keeps its own licence. Tool cards and cited sources link to where the data came from, and most cards name the provider; the
licences and attributions the providers ask for are listed here.

| Service | Tool or focus | Licence or terms |
|---|---|---|
| **Open-Meteo** (api.open-meteo.com, air-quality-api.open-meteo.com, geocoding-api.open-meteo.com) | Weather `/weather`, Air quality `/air` (with Copernicus CAMS data), place lookups, *Weather here*, the morning briefing | Data **CC BY 4.0**, attribution required: "Weather data by Open-Meteo.com", https://open-meteo.com/en/licence. Place names from GeoNames (**CC BY 4.0**) |
| **Wikipedia** (\*.wikipedia.org API) | Wikipedia `/wiki`, Wikipedia focus, pages it reads | Text **CC BY-SA 4.0** (https://creativecommons.org/licenses/by-sa/4.0/); attribution by title and link to the article |
| **Wikidata** (www.wikidata.org, query.wikidata.org) | Country facts `/country` | Data **CC0 1.0** (public domain dedication) |
| **Wikimedia Commons** (commons.wikimedia.org API) | Pictures shown with web and news answers | Each file under its own licence (mostly CC BY, CC BY-SA, public domain), named on its file page |
| **Openverse** (api.openverse.org) | Pictures shown with web and news answers | Openverse's terms; each image under its own CC licence or public domain mark, named on its source page |
| **OpenStreetMap Nominatim** (nominatim.openstreetmap.org) | Location search `/place`, place lookups for weather, sun and distances | Data **© OpenStreetMap contributors**, **ODbL 1.0** (https://www.openstreetmap.org/copyright); Nominatim usage policy (at most one request a second, results cached) |
| **OpenAlex** (api.openalex.org) | Scientific research `/research`, Academic focus | Data **CC0 1.0** |
| **arXiv** (export.arxiv.org API) | arXiv papers `/arxiv`, Academic focus | arXiv API terms of use, which ask for the acknowledgement "Thank you to arXiv for use of its open access interoperability" (shown on the card); papers keep their authors' licences |
| **Crossref** (api.crossref.org) | Citations `/cite` | Bibliographic metadata, which Crossref makes available without restriction; Crossref's REST API etiquette |
| **Open Library** (openlibrary.org API) | Books `/books` | Internet Archive / Open Library terms; data mostly **CC0** |
| **Free Dictionary API** (api.dictionaryapi.dev) | Dictionary `/define` | Definitions come from **Wiktionary**: **CC BY-SA 4.0** (https://en.wiktionary.org); the card links to the source page |
| **USGS Earthquake Hazards Program** (earthquake.usgs.gov) | Earthquakes `/quake` | U.S. Government work: **public domain** (credit "U.S. Geological Survey" requested) |
| **NASA Image and Video Library** (images-api.nasa.gov) | NASA images `/nasa` | NASA media is **generally not copyrighted**; some images credit others, and NASA's name and logos may not be used to imply endorsement |
| **Nager.Date** (date.nager.at) | Public holidays `/holiday` | Free public API; project **MIT License** (https://github.com/nager/Nager.Date) |
| **FRED**, Federal Reserve Bank of St. Louis (fred.stlouisfed.org) | Economic data `/econ` (US series) | FRED's terms of use; some series' owners have their own terms; source named on the card |
| **World Bank** (api.worldbank.org) | Economic data `/econ` (countries) | Most World Bank data is **CC BY 4.0** under its terms of use for datasets; source named on the card |
| **Frankfurter** (api.frankfurter.app) with **European Central Bank** reference rates; **open.er-api.com** | Currency `/currency` | Frankfurter is free and open source; ECB reference rates are free to reuse with the source named; ExchangeRate-API terms for other currencies |
| **Stack Exchange API** (api.stackexchange.com) | Code focus, Stack Overflow pages it reads | Posts **CC BY-SA** (version by post date, https://stackoverflow.com/help/licensing); attribution by link to the question; the API's `backoff` is obeyed |
| **GitHub REST API** (api.github.com), **PyPI** (pypi.org JSON API), **npm registry** (registry.npmjs.org, api.npmjs.org) | GitHub `/github`, Python packages `/pypi`, JavaScript packages `/npm` | Each service's terms of service and API rate limits; anonymous requests only |
| **RSS feeds** (BBC, NPR, Ars Technica, The Verge, ScienceDaily, Phys.org, Hacker News via hnrss.org, Polygon, Eurogamer) or a feed you name | News headlines `/news` | Each publisher's terms; headlines and links only |
| **YouTube** (www.youtube.com) and **Reddit** (old.reddit.com JSON) | YouTube and Reddit focus, pages you ask about | Read like a browser would, under each site's terms; often refused for programs, in which case the description or snippet is used |
| **Yahoo Finance** (query1/query2.finance.yahoo.com, unofficial) | Market quotes `/stocks`, **off by default** | Not an official API; Yahoo's terms of service. Delayed quotes, for information only |
| **ipify** (api.ipify.org) and **ipwho.is** | IP address `/ip`, **off by default** | Each provider's terms; tells them your IP address |
| **Any web page** you name, or the site of a cited source | Website info `/site`, ask about a page, site icons | Each site's terms |

Feeds you follow in Arctolite News, mail servers you add to Arctolite Mail, calendars you subscribe to, and web pages you open
are contacted directly, under their own terms.

## Arctolite for Mac 1.2.0: data built into the apps
| What | Where | Source and licence |
|---|---|---|
| **World English Bible** | Bible (works offline from the start) | Text from github.com/seven1m/open-bibles, **public domain**. The name is a trademark of eBible.org, used only to identify the text. |
| **Bible cross references** | Bible | **OpenBible.info** (www.openbible.info/labs/cross-references), **CC BY 4.0**. Converted to a smaller form. |
| **Stars and constellations** | Almanac's star map | **Wikidata**, **CC0 1.0** (made with `mac/Apps/Almanac/Data/make-sky.py`). |
| **Leaflet 1.9.4** | Weather's map | © Volodymyr Agafonkin and contributors, BSD 2-Clause (built in, not loaded from a server). |
| **Physical constants** | Calculator | CODATA 2022 values (NIST), facts in the public domain. |

## Arctolite for Mac: libraries in every app
Each Mac app is self-contained: besides the libraries listed above for its Windows sibling, it includes the ones below. The full licence texts are in
`Arctolite-Mac-Licenses.txt`, next to the downloads on the release page.

| Library | Licence |
|---|---|
| **.NET 10 runtime** (10.0.14) | © .NET Foundation and Contributors, **MIT** (https://github.com/dotnet/runtime) |
| **Avalonia 12.2.1** (Desktop, Native, Skia, HarfBuzz, Themes.Fluent, Fonts.Inter) | © The AvaloniaUI Project, **MIT** (https://github.com/AvaloniaUI/Avalonia). The Inter font: SIL Open Font License 1.1 |
| **MicroCom.Runtime 0.11.7** | © Nikita Tsukanov, **MIT** |
| **SkiaSharp 3.119.4** and **HarfBuzzSharp 8.3.1.3** | © Microsoft Corporation, **MIT** (https://github.com/mono/SkiaSharp); Skia © Google, BSD 3-Clause; HarfBuzz, "Old MIT" licence |
| **SQLitePCLRaw 3.0.5** (core, config, provider, bundle) | © SourceGear, LLC, **Apache 2.0**; SQLite itself is in the public domain |
| **System.IO.Packaging 10.0.2** | © Microsoft Corporation, **MIT** |
| **sherpa-onnx 1.13.8** (AI, voices) | © Xiaomi Corporation, **Apache 2.0** |
| **llama.cpp** (AI) | **MIT**; its licence is inside the app |
