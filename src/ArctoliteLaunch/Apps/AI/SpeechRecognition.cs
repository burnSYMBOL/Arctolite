using Arctolite.Core.Apps.AI;
using Arctolite.Core.Persistence;
using Arctolite.Core.Speech;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// The one "Speech recognition" choice every dictation follows (Arctolite AI, the AI island, Arctolite Center's AI tile,
/// Translate's English turns, Edges dictation, Voice Memos' Transcribe): Accurate (sherpa-onnx with a Parakeet or Whisper
/// model, the default), Fast (Vosk) or Windows. Saved in speech-recognition.json in the launcher's data folder.
/// Settings pages (Arctolite AI, the island, Edges, the intro) bind to <see cref="S"/>, <see cref="Set"/>,
/// <see cref="Changed"/> and the helpers below; everything that listens asks <see cref="Effective"/> and makes its
/// listener here.
/// </summary>
internal static class SpeechRecognition
{
    static readonly JsonStore<SpeechRecognitionSettings> Store = new(Path.Combine(Storage.DataDir, "speech-recognition.json"));
    static SpeechRecognitionSettings? _s;

    public static SpeechRecognitionSettings S
    {
        get
        {
            if (_s is not null) return _s;
            try { _s = Store.Load().Value; } catch (Exception ex) { Log.Warn("Speech recognition settings: " + ex.Message); _s = new SpeechRecognitionSettings(); }
            if (!Enum.IsDefined(_s.Engine)) _s.Engine = SpeechEngine.Accurate;
            _s.Model = AsrCatalog.For(_s.Model).Key;
            return _s;
        }
    }

    /// <summary>Raised (on the thread that changed it, normally the UI thread) after a change.</summary>
    public static event Action? Changed;

    public static void Set(SpeechEngine engine, string? model = null)
    {
        S.Engine = engine;
        if (model is not null) S.Model = AsrCatalog.For(model).Key;
        var copy = new SpeechRecognitionSettings { Engine = S.Engine, Model = S.Model };
        Task.Run(() => { try { Store.Save(copy); } catch (Exception ex) { Log.Warn("Speech recognition save: " + ex.Message); } });
        Changed?.Invoke();
    }

    public static AsrModel Model => AsrCatalog.For(S.Model);

    /// <summary>What this PC uses for the saved choice (Accurate needs x64/ARM64, Fast needs x64).</summary>
    public static SpeechEngine Effective => Resolve(S.Engine);

    public static SpeechEngine Resolve(SpeechEngine wanted) => SpeechPlanner.Resolve(wanted, SpeechAssets.AccurateSupported, SpeechAssets.VoskSupported);

    /// <summary>The engines this PC can offer, in order, with their labels for choice chips.</summary>
    public static IReadOnlyList<(SpeechEngine Engine, string Label)> Choices
    {
        get
        {
            var list = new List<(SpeechEngine, string)>();
            if (SpeechAssets.AccurateSupported) list.Add((SpeechEngine.Accurate, "Accurate"));
            if (SpeechAssets.VoskSupported) list.Add((SpeechEngine.Fast, "Fast"));
            list.Add((SpeechEngine.Windows, "Windows"));
            return list;
        }
    }

    /// <summary>The downloads an engine needs (none for Windows).</summary>
    public static IReadOnlyList<SpeechComponent> Parts(SpeechEngine e) => e switch
    {
        SpeechEngine.Accurate => SpeechAssets.AccurateParts(Model),
        SpeechEngine.Fast => new[] { SpeechAssets.VoskRuntime, SpeechAssets.VoskModel },
        _ => Array.Empty<SpeechComponent>(),
    };

    public static bool Ready(SpeechEngine e) => Parts(e).All(p => p.IsReady);

    /// <summary>Bytes still to download for an engine.</summary>
    public static long DownloadSize(SpeechEngine e) => Parts(e).Where(p => !p.IsReady).Sum(p => p.Size);

    /// <summary>The effective engine is offline and downloaded (or it's Windows, which needs nothing).</summary>
    public static bool ReadyNow => Ready(Effective);

    /// <summary>"Accurate: Parakeet 110M, on this PC (English)".</summary>
    public static string Describe(SpeechEngine e) => SpeechPlanner.Describe(e, Model);

    /// <summary>A short line for settings: what each choice means on this PC.</summary>
    public static string Explain =>
        (SpeechAssets.AccurateSupported ? $"Accurate: NVIDIA Parakeet or OpenAI Whisper on this PC ({AsrCatalog.Megabytes(SpeechAssets.AccurateParts(Model).Sum(p => p.Size))} once for {Model.Name}). " : "")
        + (SpeechAssets.VoskSupported ? "Fast: Vosk, a small download, less accurate. " : "")
        + "Windows: Windows' own dictation (needs Online speech recognition on in Windows Settings › Privacy & security › Speech). Nothing you say leaves this PC with Accurate or Fast.";

    /// <summary>Downloads (and checks) what an engine needs.</summary>
    public static Task EnsureAsync(SpeechEngine e, IProgress<DownloadProgress>? progress, CancellationToken ct) =>
        Task.Run(() => SpeechAssets.EnsureAsync(Parts(e), progress, ct), ct);

    /// <summary>A one-shot dictation (stops at a pause, or on Stop with Hold) with an engine that's ready.</summary>
    public static IDictation MakeDictation(SpeechEngine e) => e switch
    {
        SpeechEngine.Accurate => new SherpaDictation(Model),
        SpeechEngine.Fast => new VoskDictation(),
        _ => new WindowsDictation(),
    };

    /// <summary>A continuous listener (voice chat, Edges dictation). <paramref name="windowsPauseMs"/>: Windows' end-silence.</summary>
    public static IVoiceListener MakeListener(SpeechEngine e, VadSettings vad, int windowsPauseMs) => e switch
    {
        SpeechEngine.Accurate => new SherpaListener(Model, vad),
        SpeechEngine.Fast => new VoskListener(vad),
        _ => new WindowsListener(windowsPauseMs),
    };

    /// <summary>
    /// 3.18: loads the offline recogniser for <paramref name="e"/> in the background (island opened, mic button about to
    /// be used) when it's downloaded and not loaded. Nothing for Windows' speech. Never downloads, never throws.
    /// </summary>
    public static void Warm(SpeechEngine e)
    {
        try
        {
            if (e == SpeechEngine.Accurate) SherpaAsr.Warm(Model);
            else if (e == SpeechEngine.Fast) VoskApi.Warm();
        }
        catch (Exception ex) { Log.Info("Speech warm: " + ex.Message); }
    }

    /// <summary>"On this PC (Accurate)" for status pills.</summary>
    public static string Where(SpeechEngine e) => e switch
    {
        SpeechEngine.Accurate => "On this PC (Accurate)",
        SpeechEngine.Fast => "On this PC (Fast)",
        _ => "Windows speech",
    };
}
