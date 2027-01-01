using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// "Transcribe": Apple's speech recognition, on this Mac only (never sent anywhere). The recording is decoded to 16 kHz and
/// recognised in pieces of up to 50 seconds cut at its quietest places, with each word's time (so clicking a word plays from
/// there), while the loudness and brightness of each 10 ms are measured for a guess at the speakers.
/// </summary>
public static class MemoTranscriber
{
    /// <summary>The checks: recognises in place of macOS (samples at 16 kHz → words, each with its times in the piece).</summary>
    internal static Func<short[], string>? StandIn { get; set; }
    static string? _language, _chosen; static bool _looked; static Task<List<string>>? _languages;
    /// <summary>The language picked in Settings (null: the Mac's).</summary>
    public static string? Chosen { get => _chosen; set { if (_chosen == value) return; _chosen = value; _looked = false; } }
    /// <summary>What can be recognised without the internet here. Takes a moment the first time.</summary>
    public static Task<List<string>> Languages() => StandIn is not null ? Task.FromResult<List<string>>(["de-DE", "en-GB", "en-US", "fr-FR"]) : _languages ??= Task.Run(() => (Mem.Take(Mem.mem_languages()) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList());
    public static string NameOf(string language) { try { return CultureInfo.GetCultureInfo(language).DisplayName; } catch (CultureNotFoundException) { return language; } }
    /// <summary>The Mac's language when it can be recognised without the internet, else English; null when neither can.</summary>
    public static string? Language { get { if (!_looked) { _looked = true; var mine = CultureInfo.CurrentUICulture.Name is { Length: > 0 } c ? c : CultureInfo.CurrentCulture.Name; _language = StandIn is not null ? _chosen ?? "en-US" : new[] { _chosen ?? "", mine, "en-US" }.FirstOrDefault(l => l.Length > 0 && Mem.mem_speech_language(l) == 1); } return _language; } }
    public static bool Available => StandIn is not null || Language is not null;
    public const string Unavailable = "This Mac hasn't got the speech model for its language yet. Turn on Dictation in System Settings › Keyboard once; macOS then downloads it.";

    /// <summary>May it? Asks the first time (macOS' question).</summary>
    public static async Task<bool> AllowedAsync() { if (StandIn is not null) return true; int a = Mem.mem_access(1); if (a == 0) a = await Mem.Ask(true); return a == 2; }
    /// <summary>It may already (nothing is asked).</summary>
    public static bool Allowed => StandIn is not null || Mem.mem_access(1) == 2;

    /// <summary>The recording's words with their times and a guess at the speakers. <paramref name="progress"/> gets 0..1.</summary>
    public static Task<MemoTranscript> TranscribeWordsAsync(string path, IProgress<double>? progress, CancellationToken ct, string? language = null) => MemoAudio.WithWav(path, 16000, wav =>
    {
        var fmt = Wav.Header(wav); var words = new List<TranscriptWord>(); var features = new AudioFeatures(16000); const int Most = 50 * 16000, Block = 1600; var piece = new List<short>(Most + Block); long start = 0, total = fmt.DataLength / 2; var buf = new byte[Block * 2]; string? trouble = null; int worked = 0;
        void Recognise(int n)
        {
            ct.ThrowIfCancellationRequested(); var s = CollectionsMarshal.AsSpan(piece)[..n].ToArray(); double at = start / 16000.0; int loud = 0; foreach (var x in s) if (Math.Abs((int)x) > 300) loud++;
            if (loud > 160) { string? why = null; var text = StandIn is { } f ? f(s) : Mem.Speech(language ?? Language!, s, out why); if (text is null) trouble = why; else { worked++; foreach (var l in text.Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var p = l.Split('\t'); if (p.Length != 3) continue; double from = at + double.Parse(p[1], CultureInfo.InvariantCulture); words.Add(new TranscriptWord { Word = p[0], Start = from, End = from + double.Parse(p[2], CultureInfo.InvariantCulture) }); } } }
            piece.RemoveRange(0, n); start += n; progress?.Report(total > 0 ? start / (double)total : 1);
        }
        while (true)
        {
            int got = wav.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false) & ~1; if (got > 0) { features.Add(buf.AsSpan(0, got)); piece.AddRange(MemoryMarshal.Cast<byte, short>(buf.AsSpan(0, got))); }
            if (got < buf.Length) break; if (piece.Count < Most) continue;
            // The quietest tenth of a second in the second half: probably between two sentences.
            var a = CollectionsMarshal.AsSpan(piece); int best = Most; double least = double.MaxValue; for (int i = Most / 2; i + Block <= piece.Count; i += Block / 2) { double sum = 0; for (int k = i; k < i + Block; k += 4) sum += Math.Abs((int)a[k]); if (sum < least) { least = sum; best = i + Block / 2; } } Recognise(best);
        }
        if (piece.Count > 0) Recognise(piece.Count); if (worked == 0 && trouble is not null) throw new InvalidOperationException(trouble);
        return new MemoTranscript { Words = words, Speakers = Diarizer.Label(words, features.Rms, features.Zcr) };
    }, ct);

    // ───────── saved transcripts ─────────

    static string FileOf(Memo m) { var d = Path.Combine(AppHost.DataDir(MemosApp.Info), "Transcripts"); Directory.CreateDirectory(d); return Path.Combine(d, m.Id + ".json"); }
    public static MemoTranscript? Load(Memo m) { try { var f = FileOf(m); return File.Exists(f) ? JsonSerializer.Deserialize<MemoTranscript>(File.ReadAllText(f), AppHost.Json) : null; } catch (Exception ex) when (ex is IOException or JsonException) { Log.Info("Memo transcript: " + ex.Message); return null; } }
    public static void Save(Memo m, MemoTranscript t) { try { Storage.Put(FileOf(m), JsonSerializer.SerializeToUtf8Bytes(t, AppHost.Json)); } catch (IOException ex) { Log.Info("Memo transcript save: " + ex.Message); } }
    public static void Delete(Memo m) { try { File.Delete(FileOf(m)); } catch (IOException) { } }
    public static void Copy(Memo from, Memo to) { try { if (File.Exists(FileOf(from))) File.Copy(FileOf(from), FileOf(to), true); } catch (IOException) { } }
}
