using System.Globalization;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Voices;

/// <summary>
/// The voices every app can read aloud with, in one place (Arctolite AI, Bible and Translate): Piper's natural voices
/// (<see cref="VoiceCatalog"/>; downloaded once into Arctolite AI's speech folder, shared by all three) and the
/// voices installed in Windows. Each app keeps its own choice per language ("es" → "piper:es_ES-davefx-medium");
/// <see cref="Resolve"/> turns that into the voice to read with now.
/// <para>
/// Windows 11's "Natural" voices (Narrator's Aria, Jenny, Guy…) are not available here: Windows only registers them
/// for Narrator, not with Windows.Media.SpeechSynthesis (OneCore) or SAPI, so <see cref="WindowsVoices.All"/> can't
/// list them. If a future Windows (or a SAPI/OneCore adapter) does expose one, its name contains "(Natural)" and it is
/// ranked above the older Windows voices (<see cref="VoiceChooser.IsNaturalWindowsVoice"/>).
/// </para>
/// </summary>
internal static class VoiceLibrary
{
    /// <summary>A natural voice is on this PC with Piper itself (the engine is a one-time 22 MB download).</summary>
    public static bool IsDownloaded(string key) =>
        VoiceCatalog.Find(key) is not null && SpeechAssets.Piper.IsReady && SpeechAssets.Voice(key).IsReady;

    /// <summary>What a natural voice still needs to download, in bytes (the engine the first time).</summary>
    public static long DownloadSize(string key)
    {
        if (VoiceCatalog.Find(key) is not { } v) return 0;
        return (SpeechAssets.Piper.IsReady ? 0 : SpeechAssets.Piper.Size) + (SpeechAssets.Voice(key).IsReady ? 0 : v.Size);
    }

    /// <summary>Every voice: the natural ones (ready when downloaded) and the installed Windows ones.</summary>
    public static IReadOnlyList<VoiceOption> Options()
    {
        var list = new List<VoiceOption>();
        bool runtime = SpeechAssets.Piper.IsReady;
        foreach (var v in VoiceCatalog.All)
            list.Add(new VoiceOption(VoiceKind.Piper, VoiceOption.PiperId(v.Key), v.Name, v.Tag, runtime && SpeechAssets.Voice(v.Key).IsReady, true));
        bool hd = SpeechAssets.KokoroReady;
        if (SpeechAssets.KokoroSupported)
            foreach (var k in KokoroCatalog.All)
                list.Add(new VoiceOption(VoiceKind.Kokoro, k.Id, k.Name, k.Tag, hd, true));
        foreach (var w in WindowsVoices.All)
            list.Add(new VoiceOption(VoiceKind.Windows, VoiceOption.WindowsId(w.Id), w.Name, w.Language, true, VoiceChooser.IsNaturalWindowsVoice(w.Name)));
        return list;
    }

    /// <summary>The key an app's per-language choice is saved under ("pt" for "pt-BR", "no" for "nb").</summary>
    public static string LanguageKey(string language) => VoiceCatalog.Languages.Normalize(VoiceCatalog.Split(language).Language);

    /// <summary>
    /// The voice to read <paramref name="language"/> with now (null when this PC has none for it): the app's own choice,
    /// else the natural voice shared by every app (<see cref="SharedFor"/>), else another downloaded natural voice, else
    /// a Windows voice.
    /// </summary>
    public static VoiceOption? Resolve(string language, IReadOnlyDictionary<string, string>? chosen) =>
        VoiceChooser.Choose(language, chosen is not null && chosen.TryGetValue(LanguageKey(language), out var id) ? id : null, Options(), SharedFor(language));

    // ───────── the voice shared by every app ─────────

    static SharedVoices? _shared;
    static SharedVoices Shared => _shared ??= AppHost.Load<SharedVoices>(AIApp.Info, "shared-voices.json");

    /// <summary>
    /// The natural voice every app uses for <paramref name="language"/> when it has no choice of its own ("piper:…", or
    /// null when no natural voice for it is downloaded): the one last picked or downloaded in any app, else the most
    /// recently downloaded one.
    /// </summary>
    public static string? SharedFor(string language)
    {
        try { return VoiceChooser.SharedDefault(language, Shared.For(language), DownloadedNewestFirst()); }
        catch (Exception ex) { Log.Warn("Shared voice: " + ex.Message); return null; }
    }

    /// <summary>The shared natural voice for a language (null when there's none): Piper or Kokoro, and its key.</summary>
    public static (VoiceKind Kind, string Key)? SharedNatural(string language) => SharedFor(language) switch
    {
        { } id when id.StartsWith(VoiceOption.PiperPrefix, StringComparison.Ordinal) => (VoiceKind.Piper, id[VoiceOption.PiperPrefix.Length..]),
        { } id when id.StartsWith(VoiceOption.KokoroPrefix, StringComparison.Ordinal) => (VoiceKind.Kokoro, id[VoiceOption.KokoroPrefix.Length..]),
        _ => null,
    };

    /// <summary>A natural voice (Piper or Kokoro) for this language is on this PC.</summary>
    public static bool HasNatural(string language) =>
        VoiceCatalog.ForLanguage(language).Any(v => IsDownloaded(v.Key)) || SpeechAssets.KokoroReady && KokoroCatalog.ForLanguage(language).Any();

    // ───────── the first-use question (3.7) ─────────

    /// <summary>Whether to ask about a natural voice before the first reading in <paramref name="language"/>.</summary>
    public static bool ShouldAskFirstUse(string language)
    {
        try { return Shared.ShouldAsk(language, HasNatural(language), VoiceCatalog.Suggest(language) is not null); }
        catch (Exception ex) { Log.Warn("Voice prompt: " + ex.Message); return false; }
    }

    /// <summary>"Use Windows voice" or "Not now": don't ask again for this language.</summary>
    public static void FirstUseAnswered(string language)
    {
        if (Shared.Answered(language)) AppHost.Save(AIApp.Info, Shared, "shared-voices.json");
    }

    /// <summary>A natural voice was picked or downloaded in some app: every app without a choice of its own uses it now.</summary>
    public static void Remember(string voiceId)
    {
        if (!Shared.Remember(voiceId)) return;
        AIVoice.Forget();
        AppHost.Save(AIApp.Info, Shared, "shared-voices.json");
        Changed?.Invoke();
    }

    /// <summary>The downloaded natural voices, the most recently downloaded first.</summary>
    static List<string> DownloadedNewestFirst()
    {
        var list = new List<(string Key, DateTime When)>();
        if (SpeechAssets.KokoroReady)
        {
            DateTime when = DateTime.MinValue;
            try { when = File.GetLastWriteTimeUtc(Path.Combine(SpeechAssets.KokoroDir, "model.onnx")); } catch { }
            foreach (var d in new[] { "af_heart", "bf_emma" }) list.Add((VoiceOption.KokoroId(d), when));
        }
        if (!SpeechAssets.Piper.IsReady) return list.OrderByDescending(x => x.When).Select(x => x.Key).ToList();
        foreach (var v in VoiceCatalog.All)
        {
            if (!SpeechAssets.Voice(v.Key).IsReady) continue;
            DateTime when = DateTime.MinValue;
            try { when = File.GetLastWriteTimeUtc(SpeechAssets.VoiceModelPath(v.Key)); } catch { }
            list.Add((v.Key, when));
        }
        return list.OrderByDescending(x => x.When).Select(x => x.Key).ToList();
    }

    /// <summary>A natural voice worth offering for a language when the one in use isn't natural (null when there's none, or one is already downloaded).</summary>
    public static NaturalVoice? Upgrade(string language) =>
        HasNatural(language) ? null : VoiceCatalog.Suggest(language);

    /// <summary>"Spanish" (in the PC's language) for "es".</summary>
    public static string LanguageName(string language)
    {
        try { return CultureInfo.GetCultureInfo(LanguageKey(language) == "no" ? "nb" : language).DisplayName; }
        catch { return language; }
    }

    public static string Size(long bytes) => AIWindow.Bytes(bytes);

    // ───────── downloads (shared by every window) ─────────

    public sealed class Download
    {
        public required string Key { get; init; }
        public double Fraction { get; set; }
        public CancellationTokenSource Cancel { get; } = new();
    }

    static readonly Dictionary<string, Download> Running = new();

    /// <summary>A download started, moved on or ended, or a voice was deleted (raised on the UI thread).</summary>
    public static event Action? Changed;

    public static Download? Downloading(string key) => Running.GetValueOrDefault(key);

    /// <summary>
    /// Downloads a natural voice (and Piper, the first time), checked against its pinned SHA-256. True when it's
    /// ready, false when cancelled; throws when it fails. Call on the UI thread.
    /// </summary>
    public static async Task<bool> DownloadAsync(string key)
    {
        if (VoiceCatalog.Find(key) is null) throw new ArgumentException("Unknown voice " + key);
        if (Running.TryGetValue(key, out var running))
        {
            while (Running.ContainsKey(key)) await Task.Delay(250);
            return IsDownloaded(key);
        }
        var d = new Download { Key = key };
        Running[key] = d;
        Changed?.Invoke();
        var voiceName = VoiceCatalog.Find(key)?.Name ?? key;
        using var live = Arctolite.UI.Notifications.LiveActivities.Job("voice.dl." + key, "translate", "Downloading voice", voiceName);
        var progress = new Progress<DownloadProgress>(p =>
        {
            d.Fraction = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0, 1) : 0;
            live.Report(d.Fraction);
            Changed?.Invoke();
        });
        try
        {
            var parts = new[] { SpeechAssets.Piper, SpeechAssets.Voice(key) };
            await Task.Run(() => SpeechAssets.EnsureAsync(parts, progress, d.Cancel.Token));
            Remember(VoiceOption.PiperId(key)); // downloaded in one app: every app can read with it
            Arctolite.UI.Notifications.AppAlerts.Finished("translate", "Voice downloaded", voiceName + " can read aloud in every app.", "voice-" + key, banner: false);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { Log.Warn("Voice download: " + ex.Message); throw; }
        finally
        {
            Running.Remove(key);
            Changed?.Invoke();
        }
    }

    public static void Cancel(string key) { if (Running.TryGetValue(key, out var d)) d.Cancel.Cancel(); }

    /// <summary>The download key of Kokoro's package (every HD voice in one).</summary>
    public const string KokoroKey = "kokoro";

    /// <summary>
    /// Downloads the Natural HD voices (sherpa-onnx's engine for this processor and the Kokoro model), checked against
    /// their pinned SHA-256s, and remembers <paramref name="voiceKey"/> for every app. True when ready, false when
    /// cancelled; throws when it fails. Call on the UI thread.
    /// </summary>
    public static async Task<bool> DownloadKokoroAsync(string voiceKey = "af_heart")
    {
        if (!SpeechAssets.KokoroSupported) throw new PlatformNotSupportedException("The HD voices need an x64 or ARM64 PC.");
        if (Running.ContainsKey(KokoroKey))
        {
            while (Running.ContainsKey(KokoroKey)) await Task.Delay(250);
            return SpeechAssets.KokoroReady;
        }
        var d = new Download { Key = KokoroKey };
        Running[KokoroKey] = d;
        Changed?.Invoke();
        using var live = Arctolite.UI.Notifications.LiveActivities.Job("voice.dl.kokoro", "translate", "Downloading voices", "Natural HD voices");
        var progress = new Progress<DownloadProgress>(p =>
        {
            d.Fraction = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0, 1) : 0;
            live.Report(d.Fraction);
            Changed?.Invoke();
        });
        try
        {
            var parts = SpeechAssets.KokoroParts;
            await Task.Run(() => SpeechAssets.EnsureAsync(parts, progress, d.Cancel.Token));
            Remember(VoiceOption.KokoroId(voiceKey));
            Arctolite.UI.Notifications.AppAlerts.Finished("translate", "HD voices downloaded", "The Natural HD voices can read aloud in every app.", "voice-kokoro");
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { Log.Warn("HD voices download: " + ex.Message); throw; }
        finally
        {
            Running.Remove(KokoroKey);
            Changed?.Invoke();
        }
    }

    /// <summary>Deletes the HD voices' model (stop reading first). True when it's gone.</summary>
    public static async Task<bool> DeleteKokoroAsync()
    {
        await KokoroEngine.ReleaseAsync();
        bool ok = SpeechAssets.DeleteKokoro();
        AIVoice.Forget();
        Changed?.Invoke();
        return ok;
    }

    /// <summary>Deletes a downloaded natural voice. Stop reading with it first.</summary>
    public static bool Delete(string key)
    {
        bool ok = SpeechAssets.DeleteVoice(key);
        AIVoice.Forget();
        Changed?.Invoke();
        return ok;
    }
}
