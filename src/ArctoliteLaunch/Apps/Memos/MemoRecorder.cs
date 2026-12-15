using System.Diagnostics;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.Render;
using Windows.Storage;

namespace Arctolite.UI.Apps.Memos;

/// <summary>Why recording didn't start, in words people can act on.</summary>
public enum MicProblem { None, NoMicrophone, Denied, InUse, Failed, /** Settings › Privacy › Microphone is off. */ TurnedOff }

public sealed class MicException(MicProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public MicProblem Problem { get; } = problem;
}

/// <summary>A microphone you can pick.</summary>
public sealed record MicInfo(string Id, string Name, bool IsDefault);

/// <summary>
/// Records the microphone with Windows.Media.Audio.AudioGraph: the device input goes to a file output node
/// (AAC in .m4a, or WAV for lossless) and to a frame output node that feeds the live waveform and the level meter.
/// Pause stops the graph (the file stays open and carries on when it starts again); Done finalises the file.
/// Frames arrive on the audio thread; <see cref="Level"/> and <see cref="PeaksAdded"/> are raised there.
/// </summary>
public sealed class MemoRecorder : IDisposable
{
    AudioGraph? _graph;
    AudioDeviceInputNode? _input;
    AudioFileOutputNode? _file;
    AudioFrameOutputNode? _frames;
    readonly Stopwatch _clock = new();
    readonly object _lock = new();
    PeakAccumulator? _peaks;
    int _channels = 1;
    float[] _mono = Array.Empty<float>(), _raw = Array.Empty<float>();
    bool _meterBroken;

    /// <summary>The input level 0..1 (audio thread, about 100 times a second).</summary>
    public event Action<double>? Level;
    /// <summary>New waveform peaks were added (audio thread).</summary>
    public event Action? PeaksAdded;
    /// <summary>The microphone stopped working (unplugged…). Raised on a background thread.</summary>
    public event Action<string>? Failed;

    public string? Path { get; private set; }
    public bool IsRecording => _graph is not null;
    public bool IsPaused { get; private set; }
    public double Elapsed => _clock.Elapsed.TotalSeconds;

    /// <summary>A copy of the waveform so far (any thread).</summary>
    public float[] PeaksSnapshot()
    {
        lock (_lock) return _peaks?.Peaks.ToArray() ?? Array.Empty<float>();
    }

    /// <summary>The peak count so far, and the last <paramref name="count"/> peaks (for the scrolling live view).</summary>
    public float[] LastPeaks(int count)
    {
        lock (_lock)
        {
            if (_peaks is null) return Array.Empty<float>();
            var p = _peaks.Peaks;
            int n = Math.Min(count, p.Count);
            return p.GetRange(p.Count - n, n).ToArray();
        }
    }

    /// <summary>Every microphone (the default one first).</summary>
    public static async Task<List<MicInfo>> ListAsync()
    {
        var list = new List<MicInfo>();
        try
        {
            string? defId = null;
            try { defId = MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Communications); } catch { }
            try { defId ??= MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Default); } catch { }
            foreach (var d in await DeviceInformation.FindAllAsync(MediaDevice.GetAudioCaptureSelector()))
                if (d.IsEnabled) list.Add(new MicInfo(d.Id, d.Name, d.Id == defId));
        }
        catch (Exception ex) { Log.Info("Microphones: " + ex.Message); }
        return list.OrderByDescending(m => m.IsDefault).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Starts recording into <paramref name="path"/> (.m4a or .wav) from a microphone (null: Windows' default).</summary>
    public async Task StartAsync(string path, string? micId)
    {
        Dispose();
        if (!Arctolite.Core.Settings.MicrophoneGate.Enabled) throw new MicException(MicProblem.TurnedOff, Arctolite.Core.Settings.MicrophoneGate.OffDetail);
        var mics = await ListAsync();
        if (mics.Count == 0) throw new MicException(MicProblem.NoMicrophone, "No microphone was found. Plug one in, or turn it on in Windows' Sound settings.");
        try
        {
            var settings = new AudioGraphSettings(AudioRenderCategory.Media) { QuantumSizeSelectionMode = QuantumSizeSelectionMode.SystemDefault };
            var created = await AudioGraph.CreateAsync(settings);
            if (created.Status != AudioGraphCreationStatus.Success)
                throw new MicException(MicProblem.Failed, "Recording couldn't start (" + created.Status + ").", created.ExtendedError);
            var graph = created.Graph;
            _graph = graph;
            graph.UnrecoverableErrorOccurred += (_, e) => Failed?.Invoke("Recording stopped: " + e.Error);

            DeviceInformation? device = null;
            var chosen = micId is null ? null : mics.FirstOrDefault(m => m.Id == micId);
            if (chosen is not null)
            {
                try { device = await DeviceInformation.CreateFromIdAsync(chosen.Id); } catch { device = null; }
            }
            var inRes = device is null
                ? await graph.CreateDeviceInputNodeAsync(MediaCategory.Speech)
                : await graph.CreateDeviceInputNodeAsync(MediaCategory.Speech, graph.EncodingProperties, device);
            switch (inRes.Status)
            {
                case AudioDeviceNodeCreationStatus.Success: break;
                case AudioDeviceNodeCreationStatus.AccessDenied:
                    throw new MicException(MicProblem.Denied, "Microphone access is turned off for apps on this PC.", inRes.ExtendedError);
                case AudioDeviceNodeCreationStatus.DeviceNotAvailable:
                    throw new MicException(MicProblem.InUse, "The microphone isn't available. Another app may be using it exclusively, or it was unplugged.", inRes.ExtendedError);
                default:
                    throw new MicException(MicProblem.Failed, "The microphone couldn't start (" + inRes.Status + ").", inRes.ExtendedError);
            }
            _input = inRes.DeviceInputNode;

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var folder = await StorageFolder.GetFolderFromPathAsync(System.IO.Path.GetDirectoryName(path)!);
            var file = await folder.CreateFileAsync(System.IO.Path.GetFileName(path), CreationCollisionOption.GenerateUniqueName);
            Path = file.Path;
            bool wav = path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);
            var outRes = await graph.CreateFileOutputNodeAsync(file, wav ? MemoAudio.WavProfile((int)graph.EncodingProperties.SampleRate) : MemoAudio.M4a());
            if (outRes.Status != AudioFileNodeCreationStatus.Success && !wav)
                outRes = await graph.CreateFileOutputNodeAsync(file, MemoAudio.M4a(mono: false));
            if (outRes.Status != AudioFileNodeCreationStatus.Success)
                throw new MicException(MicProblem.Failed, outRes.Status == AudioFileNodeCreationStatus.FileNotFound ? "The recordings folder can't be written to." : "The recording file couldn't be made (" + outRes.Status + ").", outRes.ExtendedError);
            _file = outRes.FileOutputNode;
            _input.AddOutgoingConnection(_file);

            // The live waveform and level meter. Optional: if frames can't be read, recording carries on without them.
            try
            {
                _frames = graph.CreateFrameOutputNode();
                _input.AddOutgoingConnection(_frames);
                _channels = (int)Math.Max(1, graph.EncodingProperties.ChannelCount);
                lock (_lock) _peaks = new PeakAccumulator((int)graph.EncodingProperties.SampleRate);
                graph.QuantumStarted += OnQuantum;
            }
            catch (Exception ex) { Log.Info("Memo meter: " + ex.Message); _frames = null; }

            graph.Start();
            IsPaused = false;
            _clock.Restart();
        }
        catch (MicException) { Abort(); throw; }
        catch (UnauthorizedAccessException ex) { Abort(); throw new MicException(MicProblem.Denied, "Microphone access is turned off for apps on this PC.", ex); }
        catch (Exception ex) { Abort(); throw new MicException(MicProblem.Failed, "Recording couldn't start: " + ex.Message, ex); }
    }

    void OnQuantum(AudioGraph sender, object args)
    {
        if (_meterBroken || _frames is null || IsPaused) return;
        try
        {
            using var frame = _frames.GetFrame();
            int n = MemoAudio.ReadFrame(frame, _channels, ref _mono, ref _raw);
            if (n <= 0) return;
            var span = _mono.AsSpan(0, n);
            lock (_lock) _peaks?.Add(span);
            Level?.Invoke(Waveform.Level(span));
            PeaksAdded?.Invoke();
        }
        catch (Exception ex)
        {
            _meterBroken = true;
            Log.Info("Memo frames: " + ex.Message);
        }
    }

    public void Pause()
    {
        if (_graph is null || IsPaused) return;
        _graph.Stop();
        _clock.Stop();
        IsPaused = true;
        Level?.Invoke(0);
    }

    public void Resume()
    {
        if (_graph is null || !IsPaused) return;
        _graph.Start();
        _clock.Start();
        IsPaused = false;
    }

    /// <summary>Stops and finalises the file. Returns its path, the length and the waveform peaks.</summary>
    public async Task<(string path, double seconds, float[] peaks)> StopAsync()
    {
        var graph = _graph ?? throw new InvalidOperationException("Not recording.");
        var path = Path!;
        try { graph.Stop(); } catch { }
        _clock.Stop();
        double seconds = _clock.Elapsed.TotalSeconds;
        var peaks = PeaksSnapshot();
        try
        {
            if (_file is not null)
            {
                var r = await _file.FinalizeAsync();
                if (r != Windows.Media.Transcoding.TranscodeFailureReason.None) Log.Warn("Memo finalise: " + r);
            }
        }
        finally { Release(); }
        return (path, seconds, peaks);
    }

    void Release()
    {
        var g = _graph;
        _graph = null;
        if (g is not null) { try { g.QuantumStarted -= OnQuantum; } catch { } try { g.Dispose(); } catch { } }
        _input = null;
        _file = null;
        _frames = null;
        IsPaused = false;
    }

    /// <summary>Stops without keeping anything (the file, if made, is deleted).</summary>
    public void Abort()
    {
        var p = Path;
        Release();
        _clock.Reset();
        Path = null;
        if (p is not null) { try { File.Delete(p); } catch { } }
    }

    public void Dispose()
    {
        if (_graph is not null) Abort();
        lock (_lock) _peaks = null;
        _meterBroken = false;
    }
}
