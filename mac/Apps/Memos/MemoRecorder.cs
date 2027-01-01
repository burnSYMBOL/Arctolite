using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Memos;

/// <summary>Why recording didn't start, in words people can act on.</summary>
public enum MicProblem { None, NoMicrophone, Denied, Failed }

public sealed class MicException(MicProblem problem, string message, Exception? inner = null) : Exception(message, inner) { public MicProblem Problem { get; } = problem; }

/// <summary>A microphone you can pick.</summary>
public sealed record MicInfo(string Id, string Name, bool IsDefault);

/// <summary>
/// Records the microphone. The sound is written while it comes in, as a plain .wav in the app's own folder, so a crash, a
/// power cut or a full disk costs at most the last moment (<see cref="Left"/> finds it at the next start); the window turns
/// it into an .m4a when you're done. Paused, the microphone is closed.
/// <see cref="Level"/> is raised on the recorder's thread; <see cref="Failed"/> too.
/// </summary>
public sealed class MemoRecorder : IDisposable
{
    /// <summary>The checks: a sound file in place of the microphone and how much faster than life it plays; what macOS answers.</summary>
    internal static (string File, double Speed)? StandIn { get; set; } internal static int? StandInAccess { get; set; }
    static MemoRecorder? _now; nint _p; readonly object _lock = new(); PeakAccumulator? _peaks; long _count; bool _failed;

    /// <summary>The input level 0..1 (about 20 times a second).</summary>
    public event Action<double>? Level;
    /// <summary>It can't go on (unplugged, disk full…); what there is is safe: stop it.</summary>
    public event Action<string>? Failed;

    /// <summary>What is being said, as far as it's understood by now (on some thread). Only when a language was given.</summary>
    public event Action<string>? Said; nint _live; readonly object _liveLock = new(); double _saidAt;
    /// <summary>The checks: the words in place of macOS' (seconds so far → text).</summary>
    internal static Func<double, string>? LiveStandIn { get; set; }
    public bool Listens { get; private set; }

    public string? Path { get; private set; }
    public bool IsRecording => _p != 0;
    public bool IsPaused { get; private set; }
    public double Elapsed => Interlocked.Read(ref _count) / 48000.0;

    /// <summary>The last <paramref name="count"/> peaks (for the scrolling live view).</summary>
    public float[] LastPeaks(int count) { lock (_lock) { if (_peaks is null) return []; var p = _peaks.Peaks; int n = Math.Min(count, p.Count); return p.GetRange(p.Count - n, n).ToArray(); } }

    /// <summary>Every microphone (macOS' own choice first). Opens none of them.</summary>
    public static Task<List<MicInfo>> ListAsync() => StandIn is null ? Task.Run(Mem.Microphones) : Task.FromResult<List<MicInfo>>([new("a", "MacBook Pro Microphone", true), new("b", "Studio USB", false)]);

    /// <summary>Where a recording is while it's being made.</summary>
    static string WorkDir { get { var d = System.IO.Path.Combine(AppHost.DataDir(MemosApp.Info), "Recording"); Directory.CreateDirectory(d); return d; } }
    /// <summary>Recordings that were cut short (the app or the Mac went down).</summary>
    public static List<string> Left() => Directory.EnumerateFiles(WorkDir, "*.wav").Where(f => _now?.Path != f).Order().ToList();

    /// <summary>Starts recording with a microphone (null: macOS' choice). Asks for it the first time.</summary>
    /// <param name="stereo">Keep two channels, when the microphone has them.</param><param name="language">Show the words meanwhile, in this language.</param>
    public async Task StartAsync(string? micId, bool stereo = false, string? language = null)
    {
        if (_p != 0) return;
        int may = StandIn is null ? Mem.mem_access(0) : StandInAccess ?? 2;
        if (may == 0) may = await Mem.Ask(false);
        if (may != 2) throw new MicException(MicProblem.Denied, "Voice Memos may not use the microphone.");
        var path = System.IO.Path.Combine(WorkDir, MemoNames.FileName(DateTime.Now, ".wav", n => File.Exists(System.IO.Path.Combine(WorkDir, n))));
        lock (_lock) _peaks = new PeakAccumulator(48000); Interlocked.Exchange(ref _count, 0); _failed = false; _now = this; Path = path; IsPaused = false; string? why = null;
        _p = await Task.Run(() => { unsafe { var p = Mem.mem_record(path, micId ?? "", StandIn?.File, StandIn?.Speed ?? 1, stereo ? 2 : 1, &OnHeard, out var no); why = Mem.Take(no); return p; } });
        if (_p != 0) { if (language is not null) Listen(language); return; } _now = null; Path = null;
        throw why switch { "none" => new MicException(MicProblem.NoMicrophone, "No microphone was found. Plug one in, or choose one in System Settings › Sound."), "file" => new MicException(MicProblem.Failed, "The recording's file couldn't be made. Is the disk full?"), _ => new MicException(MicProblem.Failed, "The microphone couldn't start: " + why) };
    }

    [UnmanagedCallersOnly] static unsafe void OnHeard(float* s, int n, byte* trouble) { if (_now is not { } r) return; if (n == 0) r.Trouble(Marshal.PtrToStringUTF8((nint)trouble) ?? ""); else r.Hear(new ReadOnlySpan<float>(s, n)); }
    unsafe void Hear(ReadOnlySpan<float> s)
    {
        lock (_lock) _peaks?.Add(s); Interlocked.Add(ref _count, s.Length); Level?.Invoke(Waveform.Level(s)); if (!Listens) return;
        if (LiveStandIn is { } f) { if (Elapsed - _saidAt > 0.25) { _saidAt = Elapsed; Said?.Invoke(f(Elapsed)); } return; }
        lock (_liveLock) if (_live != 0) fixed (float* p = s) Mem.mem_live_hear(_live, p, s.Length);
    }
    unsafe void Listen(string language) { _saidAt = 0; if (LiveStandIn is null) { lock (_liveLock) _live = Mem.mem_live(language, 0, &OnSaid); Listens = _live != 0; } else Listens = true; }
    void Deafen() { Listens = false; nint l; lock (_liveLock) { l = _live; _live = 0; } if (l != 0) Mem.mem_live_end(l); }
    [UnmanagedCallersOnly] static unsafe void OnSaid(long n, byte* text) { if (_now is { Listens: true } r) r.Said?.Invoke(Marshal.PtrToStringUTF8((nint)text) ?? ""); }
    void Trouble(string why) { if (_failed) return; _failed = true; Failed?.Invoke(why); }

    public async Task PauseAsync() { if (_p == 0 || IsPaused) return; IsPaused = true; await Task.Run(() => Mem.Pause(_p, true)); Level?.Invoke(0); }
    public async Task ResumeAsync() { if (_p == 0 || !IsPaused) return; if (await Task.Run(() => Mem.Pause(_p, false)) is { } no) throw new MicException(MicProblem.Failed, no == "none" ? "No microphone was found." : no); IsPaused = false; }

    /// <summary>Stops. The .wav it wrote, its length and the waveform peaks.</summary>
    public async Task<(string Path, double Seconds, float[] Peaks)> StopAsync()
    {
        var p = _p; var path = Path!; _p = 0; await Task.Run(() => { Mem.mem_stop(p); Deafen(); }); _now = null; IsPaused = false; Path = null; float[] peaks; lock (_lock) peaks = _peaks?.Peaks.ToArray() ?? [];
        return (path, Elapsed, peaks);
    }
    /// <summary>The app is quitting: the file is closed and stays for the next start.</summary>
    public void Dispose() { if (_p == 0) return; Mem.mem_stop(_p); Deafen(); _p = 0; _now = null; }
}
