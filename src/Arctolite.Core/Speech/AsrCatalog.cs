namespace Arctolite.Core.Speech;

// NO UI here: compiled into the tests.

/// <summary>How a sherpa-onnx speech-to-text model is wired (which of the engine's model configs it fills).</summary>
public enum AsrKind
{
    /// <summary>NVIDIA NeMo transducer (Parakeet TDT): encoder, decoder, joiner, tokens.</summary>
    NemoTransducer,
    /// <summary>OpenAI Whisper: encoder, decoder, tokens.</summary>
    Whisper,
}

/// <summary>
/// One of the "Accurate" speech recognition models: a sherpa-onnx package (.tar.bz2 from the k2-fsa/sherpa-onnx
/// "asr-models" release) of which only <see cref="Files"/> are kept, in <see cref="Folder"/>.
/// <see cref="LiveText"/>: fast enough on a laptop CPU to re-read what's being said every ~0.7 s for live text.
/// </summary>
public sealed record AsrModel(string Key, string Name, string Detail, AsrKind Kind, string Folder, long Size, string Sha256,
    IReadOnlyList<string> Files, string License, bool LiveText)
{
    public string Url => AsrCatalog.ReleaseBase + Folder + ".tar.bz2";
    /// <summary>
    /// 3.22.5: the kept files one by one, from addresses whose content can't change (empty: the package is used). The
    /// last one is the last of <see cref="Files"/>: its being there means they all are.
    /// </summary>
    public IReadOnlyList<(string Name, string Url, long Size, string Sha256)> Pinned { get; init; } = Array.Empty<(string, string, long, string)>();
    /// <summary>"Parakeet 110M · 108 MB".</summary>
    public string Short => $"{Name} · {AsrCatalog.Megabytes(Size)}";
}

/// <summary>
/// Speech to text that's much more accurate than Vosk's small English model, on this PC through sherpa-onnx (the
/// engine already used for the Kokoro HD voices, so its native DLLs are shared). Measured on a Mac (Apple M-series,
/// 2 threads, sherpa-onnx 2.0.3) with 16 English commands spoken by macOS voices, half of them with white noise at about
/// 5 dB SNR (WER counts "12"/"twelve" and US/UK spellings as errors, so the real gap is bigger):
/// <list type="bullet">
/// <item>Vosk small en-us 0.15 (today's engine): WER 31 %.</item>
/// <item>Moonshine tiny / base (2026-02 quantized): 22 % / 11 %, 0.013 / 0.022 × real time.</item>
/// <item>Parakeet TDT 110M int8: 6.4 %, 0.017 × real time, 0.6 s to load — the default.</item>
/// <item>Parakeet TDT 0.6B v2 int8: 6.9 % here (best on public benchmarks), 0.054 × real time, 1.5 s to load.</item>
/// <item>Whisper base.en / small.en int8: 8.9 % / 6.4 %, 0.087 / 0.31 × real time.</item>
/// </list>
/// Sizes and SHA-256s are GitHub's release records, checked against the downloaded files.
/// </summary>
public static class AsrCatalog
{
    public const string ReleaseBase = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/";

    public const string Parakeet110M = "parakeet-110m";
    public const string Parakeet06B = "parakeet-0.6b-v2";
    public const string WhisperSmall = "whisper-small.en";
    public const string DefaultKey = Parakeet110M;

    static readonly string[] Transducer = { "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt" };

    /// <summary>
    /// Its package was replaced by the publisher on 2026-12-25, and every new download failed its integrity check. These
    /// are the publisher's own copies on Hugging Face, at a fixed revision (August 2025, as the package was before).
    /// </summary>
    const string Parakeet06BBase = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/resolve/1ab9323565ddb038682214b292f588070a538ce2/";
    static readonly (string Name, string Url, long Size, string Sha256)[] Parakeet06BFiles =
    {
        ("encoder.int8.onnx", Parakeet06BBase + "encoder.int8.onnx", 652_184_296, "a32b12d17bbbc309d0686fbbcc2987b5e9b8333a7da83fa6b089f0a2acd651ab"),
        ("decoder.int8.onnx", Parakeet06BBase + "decoder.int8.onnx", 7_257_753, "b6bb64963457237b900e496ee9994b59294526439fbcc1fecf705b31a15c6b4e"),
        ("joiner.int8.onnx", Parakeet06BBase + "joiner.int8.onnx", 1_739_080, "7946164367946e7f9f29a122407c3252b680dbae9a51343eb2488d057c3c43d2"),
        ("tokens.txt", Parakeet06BBase + "tokens.txt", 9_384, "ec182b70dd42113aff6c5372c75cac58c952443eb22322f57bbd7f53977d497d"),
    };

    public static readonly IReadOnlyList<AsrModel> All = new[]
    {
        new AsrModel(Parakeet110M, "Parakeet 110M", "NVIDIA Parakeet TDT-CTC 110M (English). Very accurate and very fast: words appear while you speak. Recommended.",
            AsrKind.NemoTransducer, "sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8", 108_035_095,
            "f628312e9fdf8686374cb01a69425c41732529d540860311f16f37cbc32cfe9b", Transducer, "CC-BY-4.0 (NVIDIA)", LiveText: true),
        new AsrModel(Parakeet06B, "Parakeet 0.6B", "NVIDIA Parakeet TDT 0.6B v2 (English). Top accuracy on long, hard or accented speech; a bigger download and about 3× slower.",
            AsrKind.NemoTransducer, "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8", Parakeet06BFiles.Sum(f => f.Size),
            "", Transducer, "CC-BY-4.0 (NVIDIA)", LiveText: false) { Pinned = Parakeet06BFiles },
        new AsrModel(WhisperSmall, "Whisper small.en", "OpenAI Whisper small (English). Accurate but the slowest: the text appears when you stop speaking.",
            AsrKind.Whisper, "sherpa-onnx-whisper-small.en", 635_693_775,
            "0cdba2b8aaab69e04847f3427cc9709574112e67913a1a84b7fec3a8729faa9a",
            new[] { "small.en-encoder.int8.onnx", "small.en-decoder.int8.onnx", "small.en-tokens.txt" }, "MIT (OpenAI)", LiveText: false),
    };

    public static AsrModel? Find(string? key) => All.FirstOrDefault(m => m.Key == key);

    /// <summary>The model for a saved key (the default for an unknown or empty one).</summary>
    public static AsrModel For(string? key) => Find(key) ?? All[0];

    /// <summary>Silero VAD v5 (MIT, snakers4) as sherpa-onnx ships it: finds where speech starts and pauses.</summary>
    public const string VadName = "silero_vad.onnx";
    public const string VadUrl = ReleaseBase + VadName;
    public const long VadSize = 643_854;
    public const string VadSha256 = "9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6";

    /// <summary>
    /// Whether a .tar.bz2 entry ("folder/file", also "./folder/file" as the Parakeet 110M package writes it) is one of
    /// the model's kept files; the file name when it is. Anything with ".." or deeper folders is never kept.
    /// </summary>
    public static string? Keep(AsrModel m, string entryName)
    {
        var path = entryName.Replace('\\', '/');
        // Rooted ("/x", "//server/x") and drive paths ("C:x") are never kept, nor anything with "..".
        if (path.StartsWith('/') || path.Contains(':')) return null;
        var all = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (all.Contains("..")) return null;
        var parts = all.Where(p => p != ".").ToArray();
        if (parts.Length != 2 || parts[0] != m.Folder) return null;
        return m.Files.Contains(parts[1]) ? parts[1] : null;
    }

    /// <summary>
    /// Unpacks the model's kept files (<see cref="Keep"/>) from an uncompressed tar stream into <paramref name="dir"/>
    /// (which must exist). Throws <see cref="InvalidDataException"/> naming the files the package didn't have.
    /// </summary>
    public static void ExtractModel(Stream tar, AsrModel m, string dir)
    {
        using var reader = new System.Formats.Tar.TarReader(tar, leaveOpen: true);
        while (reader.GetNextEntry() is { } e)
        {
            if (e.EntryType is not (System.Formats.Tar.TarEntryType.RegularFile or System.Formats.Tar.TarEntryType.V7RegularFile)) continue;
            if (Keep(m, e.Name) is not { } name) continue;
            e.ExtractToFile(Path.Combine(dir, name), true);
        }
        var missing = m.Files.Where(n => !File.Exists(Path.Combine(dir, n))).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException($"The {m.Name} package didn't have {string.Join(", ", missing)} in {m.Folder}/ (its layout may have changed).");
    }

    /// <summary>"108 MB".</summary>
    public static string Megabytes(long bytes) => $"{Math.Max(1, (bytes + 500_000) / 1_000_000)} MB";
}

/// <summary>Which speech recognition dictation uses everywhere (AI, the island, Center, Translate, Edges, Voice Memos).</summary>
public enum SpeechEngine
{
    /// <summary>sherpa-onnx with an <see cref="AsrCatalog"/> model (x64 and ARM64). The default.</summary>
    Accurate = 0,
    /// <summary>Vosk's small English model (x64 only): small and quick, less accurate.</summary>
    Fast = 1,
    /// <summary>Windows' own dictation (needs Online speech recognition on in Windows Settings).</summary>
    Windows = 2,
}

/// <summary>The shared speech recognition choice (speech-recognition.json).</summary>
public sealed class SpeechRecognitionSettings
{
    public SpeechEngine Engine { get; set; } = SpeechEngine.Accurate;
    /// <summary>The <see cref="AsrCatalog"/> model for <see cref="SpeechEngine.Accurate"/>.</summary>
    public string Model { get; set; } = AsrCatalog.DefaultKey;
}

/// <summary>Picks the engine this PC can actually use for a choice, and words it (pure).</summary>
public static class SpeechPlanner
{
    /// <summary>
    /// The engine to use: the chosen one when this PC has it, else the nearest that works (Accurate needs sherpa-onnx's
    /// x64 or ARM64 build, Fast needs Vosk's x64 build; Windows always works).
    /// </summary>
    public static SpeechEngine Resolve(SpeechEngine wanted, bool accurateSupported, bool fastSupported) => wanted switch
    {
        SpeechEngine.Accurate when accurateSupported => SpeechEngine.Accurate,
        SpeechEngine.Accurate when fastSupported => SpeechEngine.Fast,
        SpeechEngine.Fast when fastSupported => SpeechEngine.Fast,
        SpeechEngine.Fast when accurateSupported => SpeechEngine.Accurate,
        _ => SpeechEngine.Windows,
    };

    public static bool Offline(SpeechEngine e) => e != SpeechEngine.Windows;

    public static string Label(SpeechEngine e) => e switch
    {
        SpeechEngine.Accurate => "Accurate",
        SpeechEngine.Fast => "Fast",
        _ => "Windows",
    };

    public static string Describe(SpeechEngine e, AsrModel model) => e switch
    {
        SpeechEngine.Accurate => $"Accurate: {model.Name}, on this PC (English)",
        SpeechEngine.Fast => "Fast: Vosk, on this PC (English, less accurate)",
        _ => "Windows speech recognition (needs Online speech recognition in Windows Settings)",
    };
}
