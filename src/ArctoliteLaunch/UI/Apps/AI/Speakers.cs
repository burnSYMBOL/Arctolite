using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// What's being read aloud right now: the sentence (with its place in the answer's raw Markdown, see
/// <see cref="SpokenSentence.Start"/>) and, when the voice reports word boundaries (Windows voices do), the word being
/// said as an offset into <see cref="SpokenSentence.Text"/> (-1 when unknown).
/// </summary>
internal sealed record SpeechProgress(object? Owner, SpokenSentence Sentence, int WordStart = -1, int WordLength = 0);

/// <summary>
/// Reads sentences aloud in order while more are still being added: <see cref="Begin"/> starts a reading,
/// <see cref="Enqueue"/> adds sentences as an answer streams in, <see cref="EndOfText"/> says no more are coming.
/// The next sentence is synthesised while the current one plays. Everything is called and raised on the UI thread.
/// </summary>
internal interface ISpeaker : IDisposable
{
    /// <summary>A reading started (true) or ended or was stopped (false).</summary>
    event Action<bool>? SpeakingChanged;
    /// <summary>The sentence or word being said changed (null when the reading ends).</summary>
    event Action<SpeechProgress?>? Progress;
    /// <summary>A sentence couldn't be synthesised (raised once per reading).</summary>
    event Action<string>? Failed;
    bool IsSpeaking { get; }
    /// <summary>What's being read (so the right message's button can show "stop").</summary>
    object? Owner { get; }
    SpeechProgress? Current { get; }
    void Begin(object? owner);
    void Enqueue(SpokenSentence sentence);
    void EndOfText();
    void Stop();
    /// <summary>Stops, and waits until nothing is using the speech files any more.</summary>
    Task StopAsync();
}

internal static class SpeakerExtensions
{
    /// <summary>Reads a whole (finished) Markdown text.</summary>
    public static void SpeakAll(this ISpeaker s, string markdown, object? owner)
    {
        s.Begin(owner);
        var stream = new SentenceStream();
        foreach (var x in stream.Append(markdown)) s.Enqueue(x);
        foreach (var x in stream.Complete()) s.Enqueue(x);
        s.EndOfText();
    }
}

/// <summary>
/// The queue and the player shared by both voices: synthesises one sentence ahead and plays them in order through
/// Windows' media player (created the first time something is read).
/// </summary>
internal abstract class QueuedSpeaker : ISpeaker
{
    protected readonly Dispatcher Ui = Dispatcher.CurrentDispatcher;
    MediaPlayer? _player;
    readonly Queue<SpokenSentence> _text = new();
    readonly Queue<Prepared> _ready = new();
    readonly Stopwatch _playClock = new();
    Prepared? _playing;
    int _session;
    bool _active, _ended, _synthesizing, _failedOnce;
    CancellationTokenSource _cts = new();

    public event Action<bool>? SpeakingChanged;
    public event Action<SpeechProgress?>? Progress;
    public event Action<string>? Failed;
    public bool IsSpeaking => _active;
    public object? Owner { get; private set; }
    public SpeechProgress? Current { get; private set; }

    /// <summary>A sentence ready to play.</summary>
    protected sealed class Prepared : IDisposable
    {
        public required SpokenSentence Sentence { get; init; }
        public required MediaPlaybackItem Item { get; init; }
        public Action? Cleanup { get; init; }
        public void Dispose() { try { Cleanup?.Invoke(); } catch { } }
    }

    /// <summary>Turns one sentence into something to play (called on the UI thread, one at a time).</summary>
    protected abstract Task<Prepared> PrepareAsync(SpokenSentence sentence, CancellationToken ct);

    /// <summary>The voice reached a word of the sentence being played (any thread).</summary>
    protected void OnWord(Prepared p, int start, int length) => Ui.BeginInvoke(() =>
    {
        if (!ReferenceEquals(_playing, p) || Current is null) return;
        Current = Current with { WordStart = start, WordLength = length };
        Progress?.Invoke(Current);
    });

    MediaPlayer Player()
    {
        if (_player is not null) return _player;
        var p = new MediaPlayer { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Speech };
        p.CommandManager.IsEnabled = false; // not a "now playing" item in Windows' media flyout
        p.MediaEnded += (_, _) => Ui.BeginInvoke(OnEnded);
        p.MediaFailed += (_, e) =>
        {
            var msg = e.ErrorMessage;
            Ui.BeginInvoke(() => { Log.Warn("Speech playback: " + msg); OnEnded(); });
        };
        return _player = p;
    }

    public void Begin(object? owner)
    {
        Stop();
        _session++;
        _cts = new CancellationTokenSource();
        _active = true;
        _ended = false;
        _failedOnce = false;
        Owner = owner;
        Arctolite.Core.Power.Busy.Set(this, "speaking", true); // 3.19: reading aloud keeps efficiency mode off
        SpeakingChanged?.Invoke(true);
    }

    public void Enqueue(SpokenSentence sentence)
    {
        if (!_active) return;
        _text.Enqueue(sentence);
        Pump();
    }

    public void EndOfText()
    {
        if (!_active) return;
        _ended = true;
        Pump();
    }

    void Pump()
    {
        if (!_active) return;
        if (!_synthesizing && _text.Count > 0 && _ready.Count < 2)
        {
            _synthesizing = true;
            _ = SynthesizeOne(_text.Dequeue(), _session, _cts.Token);
        }
        if (_playing is null && _ready.Count > 0) PlayNext();
        else if (_playing is null && !_synthesizing && _text.Count == 0 && _ended) Finish();
    }

    async Task SynthesizeOne(SpokenSentence s, int session, CancellationToken ct)
    {
        Prepared? p = null;
        try { p = await PrepareAsync(s, ct); }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warn("Speech synthesis: " + ex.Message);
            if (session == _session && !_failedOnce) { _failedOnce = true; Failed?.Invoke(ex.Message); }
        }
        if (session != _session) { p?.Dispose(); return; }
        _synthesizing = false;
        if (p is not null) _ready.Enqueue(p);
        Pump();
    }

    void PlayNext()
    {
        var p = _playing = _ready.Dequeue();
        Current = new SpeechProgress(Owner, p.Sentence);
        Progress?.Invoke(Current);
        var player = Player();
        player.Source = p.Item;
        _playClock.Restart();
        player.Play();
        Pump(); // start synthesising the next one
    }

    void OnEnded()
    {
        // A late "ended" from the sentence before (after a stop and a quick new start) isn't this one's end.
        if (_playing is null || _playClock.ElapsedMilliseconds < 120) return;
        var done = _playing;
        _playing = null;
        if (_player is not null) _player.Source = null;
        done.Dispose();
        Pump();
    }

    void Finish()
    {
        _active = false;
        Arctolite.Core.Power.Busy.Set(this, "speaking", false);
        Owner = null;
        Current = null;
        Progress?.Invoke(null);
        SpeakingChanged?.Invoke(false);
        OnIdle();
    }

    public void Stop()
    {
        bool was = _active;
        _session++;
        try { _cts.Cancel(); } catch { }
        _text.Clear();
        while (_ready.Count > 0) _ready.Dequeue().Dispose();
        if (_playing is not null)
        {
            try { _player?.Pause(); if (_player is not null) _player.Source = null; } catch { }
            _playing.Dispose();
            _playing = null;
        }
        _synthesizing = false;
        _ended = false;
        if (was) Finish();
    }

    public virtual Task StopAsync() { Stop(); return Task.CompletedTask; }

    /// <summary>Nothing is being read any more (a voice can let go of what it loaded).</summary>
    protected virtual void OnIdle() { }

    public virtual void Dispose()
    {
        Stop();
        _player?.Dispose();
        _player = null;
    }
}

/// <summary>A voice installed in Windows (Settings › Time & language › Speech can add more).</summary>
internal sealed record WindowsVoice(string Id, string Name, string Language, string Gender);

internal static class WindowsVoices
{
    static IReadOnlyList<WindowsVoice>? _all;

    /// <summary>Every installed voice, the ones for this PC's language first. Empty when Windows has no speech.</summary>
    public static IReadOnlyList<WindowsVoice> All
    {
        get
        {
            if (_all is not null) return _all;
            try
            {
                var lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                _all = SpeechSynthesizer.AllVoices
                    .Select(v => new WindowsVoice(v.Id, v.DisplayName.Replace("Microsoft ", "").Replace(" Desktop", ""), v.Language, v.Gender == VoiceGender.Female ? "female" : "male"))
                    .OrderBy(v => v.Language.StartsWith(lang, StringComparison.OrdinalIgnoreCase) ? 0 : v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                    .ThenBy(v => v.Language).ThenBy(v => v.Name).ToList();
            }
            catch (Exception ex) { Log.Warn("Windows voices: " + ex.Message); _all = Array.Empty<WindowsVoice>(); }
            return _all;
        }
    }

    public static bool Available => All.Count > 0;

    public static string DefaultId
    {
        get { try { return SpeechSynthesizer.DefaultVoice?.Id ?? ""; } catch { return ""; } }
    }
}

/// <summary>
/// Windows' own voices (Windows.Media.SpeechSynthesis): nothing to download, no licence to worry about, works on
/// ARM64. Reports each word as it's said (word boundary metadata), so the chat can highlight it.
/// </summary>
internal sealed class WindowsSpeaker : QueuedSpeaker
{
    SpeechSynthesizer? _synth;
    string _voiceId = "";
    double _rate = 1, _pitch = 1;

    public void Configure(string? voiceId, double rate, double pitch)
    {
        _voiceId = voiceId ?? "";
        _rate = rate;
        _pitch = pitch;
    }

    protected override async Task<Prepared> PrepareAsync(SpokenSentence sentence, CancellationToken ct)
    {
        var synth = _synth ??= new SpeechSynthesizer();
        var want = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == _voiceId);
        if (want is not null && synth.Voice?.Id != want.Id) synth.Voice = want;
        synth.Options.SpeakingRate = Math.Clamp(_rate, 0.5, 3.0);
        synth.Options.AudioPitch = Math.Clamp(_pitch, 0.0, 2.0);
        synth.Options.IncludeWordBoundaryMetadata = true;
        synth.Options.IncludeSentenceBoundaryMetadata = false;
        var stream = await synth.SynthesizeTextToStreamAsync(sentence.Text).AsTask(ct);
        var source = MediaSource.CreateFromStream(stream, stream.ContentType);
        var item = new MediaPlaybackItem(source);
        Prepared? p = null;
        p = new Prepared { Sentence = sentence, Item = item, Cleanup = () => { source.Dispose(); stream.Dispose(); } };
        var hooked = new HashSet<uint>();
        void Hook(uint index)
        {
            if (!hooked.Add(index) || index >= item.TimedMetadataTracks.Count) return;
            var track = item.TimedMetadataTracks[(int)index];
            item.TimedMetadataTracks.SetPresentationMode(index, TimedMetadataTrackPresentationMode.ApplicationPresented);
            track.CueEntered += (_, a) =>
            {
                if (a.Cue is SpeechCue c && c.StartPositionInInput is int start && c.EndPositionInInput is int end && end >= start)
                    OnWord(p, start, end - start + 1);
            };
        }
        item.TimedMetadataTracksChanged += (_, a) =>
        {
            if (a.CollectionChange == Windows.Foundation.Collections.CollectionChange.ItemInserted) Hook(a.Index);
        };
        for (uint i = 0; i < item.TimedMetadataTracks.Count; i++) Hook(i);
        return p;
    }

    protected override void OnIdle()
    {
        // The synthesizer is cheap to make again; don't hold it between readings.
        _synth?.Dispose();
        _synth = null;
    }

    public override void Dispose()
    {
        base.Dispose();
        _synth?.Dispose();
        _synth = null;
    }
}

/// <summary>
/// Piper (the optional natural voices): one piper.exe per voice and speed, kept running while it reads (and a minute
/// after) so each sentence doesn't reload the model. Sentences go in as JSON lines ("--json-input"), each one written
/// to its own WAV whose path Piper prints when it's done.
/// </summary>
internal sealed class PiperSpeaker : QueuedSpeaker
{
    string _voice = SpeechAssets.VoiceList[0].Key;
    double _speed = 1;
    PiperProcess? _proc;
    readonly DispatcherTimer _idle = new() { Interval = Arctolite.Core.Speech.SpeechIdle.Current }; // 3.18: 3 idle minutes (was 1)

    public PiperSpeaker()
    {
        _idle.Tick += (_, _) => { _idle.Stop(); if (!IsSpeaking) CloseProcess(); };
    }

    public void Configure(string voice, double speed)
    {
        if (voice == _voice && Math.Abs(speed - _speed) < 0.001) return;
        _voice = voice;
        _speed = speed;
        if (!IsSpeaking) CloseProcess(); // the next reading starts one with the new voice
    }

    protected override async Task<Prepared> PrepareAsync(SpokenSentence sentence, CancellationToken ct)
    {
        _idle.Stop();
        if (_proc is null || _proc.HasExited)
        {
            _proc?.Dispose();
            var exe = Path.Combine(SpeechAssets.Dir, "piper", "piper.exe");
            double lengthScale = Math.Clamp(1 / Math.Max(0.5, _speed), 0.5, 2);
            _proc = new PiperProcess(exe, SpeechAssets.VoiceModelPath(_voice), lengthScale);
        }
        var wav = await _proc.SynthesizeAsync(sentence.Text, ct);
        var stream = new MemoryStream(wav).AsRandomAccessStream();
        var source = MediaSource.CreateFromStream(stream, "audio/wav");
        return new Prepared { Sentence = sentence, Item = new MediaPlaybackItem(source), Cleanup = () => { source.Dispose(); stream.Dispose(); } };
    }

    protected override void OnIdle() { _idle.Stop(); _idle.Start(); }

    void CloseProcess()
    {
        var p = _proc;
        _proc = null;
        if (p is not null) _ = Task.Run(p.Dispose); // waits up to 1.5 s for Piper to finish: not on the UI thread
    }

    public override async Task StopAsync()
    {
        Stop();
        var p = _proc;
        _proc = null;
        if (p is not null) await Task.Run(p.Dispose);
    }

    public override void Dispose()
    {
        base.Dispose();
        _idle.Stop();
        CloseProcess();
    }
}

/// <summary>A running piper.exe that turns lines of text into WAV files.</summary>
internal sealed class PiperProcess : IDisposable
{
    readonly Process _p;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly string _tmp = Path.Combine(Path.GetTempPath(), "ArctoliteAI-speech");
    int _disposed;

    public PiperProcess(string exe, string model, double lengthScale)
    {
        Directory.CreateDirectory(_tmp);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var a in new[] { "--model", model, "--json-input", "--length_scale", lengthScale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), "--sentence_silence", "0.1" })
            psi.ArgumentList.Add(a);
        _p = Process.Start(psi) ?? throw new InvalidOperationException("Piper didn't start.");
        _p.ErrorDataReceived += (_, _) => { }; // drained so it can't block on a full pipe
        _p.BeginErrorReadLine();
        try { _p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
    }

    public bool HasExited { get { try { return _p.HasExited; } catch { return true; } } }

    /// <summary>
    /// One sentence as WAV bytes. Requests are answered in order, so a cancelled one still reads its own reply
    /// (otherwise the next request would get it); its result is just thrown away.
    /// </summary>
    public async Task<byte[]> SynthesizeAsync(string text, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        string wav = Path.Combine(_tmp, Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            // JSON escapes everything outside ASCII, so the text gets to Piper intact whatever the code page.
            var line = JsonSerializer.Serialize(new Dictionary<string, string> { ["text"] = text.Replace('\n', ' '), ["output_file"] = wav });
            await _p.StandardInput.WriteLineAsync(line);
            await _p.StandardInput.FlushAsync();
            var reply = ReadReplyAsync(wav);
            if (await Task.WhenAny(reply, Task.Delay(TimeSpan.FromSeconds(30))) != reply)
            {
                Kill();
                throw new TimeoutException("Piper took too long.");
            }
            await reply;
            var bytes = await ReadWholeWavAsync(wav);
            ct.ThrowIfCancellationRequested();
            return bytes;
        }
        finally
        {
            try { File.Delete(wav); } catch { }
            _gate.Release();
        }
    }

    async Task ReadReplyAsync(string wav)
    {
        while (true)
        {
            var l = await _p.StandardOutput.ReadLineAsync() ?? throw new InvalidOperationException("Piper stopped (the voice file may be damaged: delete the speech files in Settings).");
            if (string.Equals(l.Trim(), wav, StringComparison.OrdinalIgnoreCase)) return;
        }
    }

    /// <summary>Piper prints the path just before it closes the file: wait until the RIFF size says it's all there.</summary>
    static async Task<byte[]> ReadWholeWavAsync(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                byte[] b;
                await using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    b = new byte[f.Length];
                    await f.ReadExactlyAsync(b);
                }
                if (b.Length >= 44 && BitConverter.ToUInt32(b, 4) + 8 <= b.Length) return b;
            }
            catch (IOException) when (attempt < 40) { }
            if (attempt >= 40) throw new InvalidOperationException("Piper couldn't read this text aloud.");
            await Task.Delay(25);
        }
    }

    void Kill() { try { if (!_p.HasExited) _p.Kill(true); } catch { } }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try { _p.StandardInput.Close(); } catch { }
        try { if (!_p.WaitForExit(1500)) Kill(); } catch { Kill(); }
        _p.Dispose();
    }
}
