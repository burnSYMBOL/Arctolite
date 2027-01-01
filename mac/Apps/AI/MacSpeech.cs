using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Core.Speech;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// macOS' own recognition and voices, through the small library in Native/ArctoliteSpeech.swift. It's loaded the first
/// time something is spoken or heard, not before.
/// </summary>
internal sealed partial class MacSpeech : ISpeechSystem, IEar
{
    const string Lib = "arctolitespeech";
    [LibraryImport(Lib)] private static unsafe partial void as_init(delegate* unmanaged[Cdecl]<int, long, byte*, double, double, void> told);
    [LibraryImport(Lib)] private static unsafe partial void as_free(byte* p);
    [LibraryImport(Lib)] private static partial int as_access(int microphone);
    [LibraryImport(Lib)] private static partial void as_ask(int microphone, long n);
    [LibraryImport(Lib)] private static unsafe partial byte* as_languages();
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial int as_on_device(string language);
    [LibraryImport(Lib)] private static unsafe partial byte* as_voices();
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static unsafe partial byte* as_usual_voice(string language);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static unsafe partial byte* as_language_of(string text);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial void as_say(long n, string text, string voice, double rate, double pitch, double volume);
    [LibraryImport(Lib)] private static partial void as_hush();
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial void as_say_own(long n, string text, double speed, double volume);
    [LibraryImport(Lib)] private static unsafe partial byte* as_own_voice();
    [LibraryImport(Lib)] private static unsafe partial void as_play(long n, byte* sound, int length, double volume);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static unsafe partial byte* as_ear_start(string language, int echo, string? file);
    [LibraryImport(Lib)] private static partial int as_ear_cancels_echo();
    [LibraryImport(Lib)] private static partial void as_ear_listen(long n);
    [LibraryImport(Lib)] private static partial void as_ear_finish();
    [LibraryImport(Lib)] private static partial void as_ear_drop();
    [LibraryImport(Lib)] private static partial void as_ear_stop();
    static unsafe string Own(byte* p) { var s = Marshal.PtrToStringUTF8((nint)p) ?? ""; as_free(p); return s; }

    // For trying it out without a microphone or a sound: a sound file is heard in its place; the voices are silent.
    static readonly string? TestFile = (Environment.GetCommandLineArgs() is [_, "--self-test", _, var sound] ? sound : Environment.GetEnvironmentVariable("ARCTOLITE_EAR_FILE")) is { Length: > 0 } f && File.Exists(f) ? f : null;
    static readonly double Volume = Environment.GetEnvironmentVariable("ARCTOLITE_SILENT") == "1" ? 0 : 1;

    static MacSpeech? _one;
    static readonly ConcurrentDictionary<long, TaskCompletionSource<Access>> Asked = new();
    static long _number;

    static MacSpeech() => NativeLibrary.SetDllImportResolver(typeof(MacSpeech).Assembly, static (name, _, _) => name == Lib && NativeLibrary.TryLoad(Path_, out var h) ? h : 0);
    static string Path_ => Environment.GetEnvironmentVariable("ARCTOLITE_SPEECH") is { Length: > 0 } p ? p : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctolitespeech.dylib"));

    public unsafe MacSpeech() { _one = this; as_init(&OnTold); }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static unsafe void OnTold(int kind, long n, byte* text, double a, double b)
    {
        // Straight from Apple's audio thread: only pass it on.
        var t = text is null ? "" : Marshal.PtrToStringUTF8((nint)text) ?? "";
        if (kind == 1) { if (Asked.TryRemove(n, out var ask)) ask.TrySetResult((Access)(int)a); return; }
        Dispatcher.UIThread.Post(() => _one?.OnUi(kind, n, t, a, b), DispatcherPriority.Input);
    }

    void OnUi(int kind, long n, string text, double a, double b)
    {
        switch (kind)
        {
            case 2: if (_open) Level?.Invoke(a, (int)Math.Round(b)); break;
            case 3: if (_open && n == _turn) Words?.Invoke(new EarWords(text, a > 0, b > 0)); break;
            case 4: if (_open && n == _turn) Nothing?.Invoke(text); break;
            case 5: if (_open) Broken?.Invoke(text); break;
            case 10: Told?.Invoke(Spoken.Began, n, -1, 0); break;
            case 11: Told?.Invoke(Spoken.Word, n, (int)a, (int)b); break;
            case 12 or 13: Told?.Invoke(Spoken.Done, n, -1, 0); break;
        }
    }

    // ───────── permissions and languages ─────────

    public Access Microphone => TestFile is not null ? Access.Yes : (Access)as_access(1);
    public Access Recognition => (Access)as_access(0);
    public Task<Access> AskAsync(bool microphone)
    {
        var n = Interlocked.Increment(ref _number); var t = new TaskCompletionSource<Access>(TaskCreationOptions.RunContinuationsAsynchronously);
        Asked[n] = t; as_ask(microphone ? 1 : 0, n); return t.Task;
    }
    public Task<IReadOnlyList<HeardLanguage>> LanguagesAsync() => Task.Run<IReadOnlyList<HeardLanguage>>(() =>
        LanguageLines().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Select(p => new HeardLanguage(p[0], p[1] == "1")).OrderBy(l => SpeechNames.Language(l.Id), StringComparer.CurrentCulture).ToList());
    static unsafe string LanguageLines() => Own(as_languages());
    public bool OnThisMac(string language) => as_on_device(language) == 1;

    // ───────── the ear ─────────

    public IEar Ear => this;
    public event Action<double, int>? Level; public event Action<EarWords>? Words; public event Action<string>? Nothing; public event Action<string>? Broken;
    bool _open; long _turn;
    public bool CancelsEcho { get; private set; }
    public async Task OpenAsync(string language, bool cancelEcho)
    {
        var problem = await Task.Run(() => Start(language, cancelEcho));
        if (problem == "language") throw SpeechTrouble.NoLanguage(language);
        if (problem is not null) throw new SpeechTrouble("The microphone couldn't be opened", problem);
        _open = true; CancelsEcho = as_ear_cancels_echo() == 1;
        if (cancelEcho && !CancelsEcho) Log.Info("Voice chat: no echo cancellation with this microphone");
    }
    static unsafe string? Start(string language, bool cancelEcho) { var p = as_ear_start(language, cancelEcho ? 1 : 0, TestFile); return p is null ? null : Own(p); }
    public void Listen() { _turn = Interlocked.Increment(ref _number); as_ear_listen(_turn); }
    public void Finish() => as_ear_finish();
    public void Drop() { _turn = 0; as_ear_drop(); }
    public Task CloseAsync() { _open = false; _turn = 0; return Task.Run(as_ear_stop); }

    // ───────── the voice ─────────

    volatile IReadOnlyList<MacVoice>? _voices;
    public IReadOnlyList<MacVoice> Voices => _voices ??= Read();
    public Task<IReadOnlyList<MacVoice>> ReadVoicesAsync() => Task.Run(() => _voices = Read());
    /// <summary>Arctolite AI's own additions (Arctolite Translate uses this file without them): downloaded voices, and who speaks with them. With them the Mac's own voice is listed too.</summary>
    internal static Func<IEnumerable<MacVoice>>? More; internal static Func<string, string, double, Func<bool>, Task<byte[]?>>? Maker;
    static IReadOnlyList<MacVoice> Read()
    {
        var all = VoiceLines().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Where(p => p.Length == 4).Select(p => new MacVoice(p[0], p[1], p[2], int.TryParse(p[3], out var q) ? q : 1)).ToList();
        if (More is null) return all;
        // The Mac's own voice: when macOS doesn't say which it is, it's one of Siri's.
        var own = OwnVoice(); var known = all.FirstOrDefault(v => v.Id == own);
        all.Insert(0, known is null && own.Length == 0 ? new MacVoice(MacVoice.Own, "This Mac's voice (Siri)", SpeechNames.Mine, 4) : new MacVoice(MacVoice.Own, "This Mac's voice" + (known is null ? "" : $" ({known.Name})"), known?.Language ?? SpeechNames.Mine, 0));
        all.AddRange(More()); return all;
    }
    static unsafe string OwnVoice() => Own(as_own_voice());
    static unsafe string VoiceLines() => Own(as_voices());
    public unsafe string UsualVoice(string language) => Own(as_usual_voice(language));
    public unsafe string LanguageOf(string text) => Own(as_language_of(text));
    int _turnToSpeak; Task _making = Task.CompletedTask;
    public void Say(long number, string text, string voice, double speed, double pitch)
    {
        if (voice == MacVoice.Own) as_say_own(number, text, speed, Volume);
        else if (voice.StartsWith(VoiceOption.KokoroPrefix, StringComparison.Ordinal) || voice.StartsWith(VoiceOption.PiperPrefix, StringComparison.Ordinal)) _making = SayNatural(_making, _turnToSpeak, number, text, voice, speed, pitch);
        else as_say(number, text, voice, Rate(speed), pitch, Volume);
    }
    /// <summary>Made in the background, one after the other; while one is heard the next is being made. If it can't be made, one of Apple's voices says it.</summary>
    async Task SayNatural(Task before, int turn, long number, string text, string voice, double speed, double pitch)
    {
        await before; if (turn != _turnToSpeak) return; byte[]? sound = null;
        try { sound = Maker is null ? null : await Maker(voice, text, speed, () => turn != Volatile.Read(ref _turnToSpeak)); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Warn("Natural voice: " + e.Message); }
        if (turn != _turnToSpeak) return; if (sound is not null) Play(number, sound); else as_say(number, text, "", Rate(speed), pitch, Volume);
    }
    public unsafe void Play(long number, byte[] sound) { fixed (byte* p = sound) as_play(number, p, sound.Length, Volume); }
    public void Hush() { Interlocked.Increment(ref _turnToSpeak); as_hush(); }
    public event Action<Spoken, long, int, int>? Told;

    /// <summary>Apple's rate (0.5 is normal) for "times as fast", measured with Samantha and Daniel: it's far from a straight line.</summary>
    internal static double Rate(double speed)
    {
        (double Times, double Rate)[] at = [(0.83, 0.35), (0.91, 0.42), (1, 0.5), (1.08, 0.52), (1.29, 0.55), (1.59, 0.6), (1.83, 0.65), (2.1, 0.7)];
        if (speed <= at[0].Times) return at[0].Rate; for (int i = 1; i < at.Length; i++) if (speed <= at[i].Times) return at[i - 1].Rate + (at[i].Rate - at[i - 1].Rate) * (speed - at[i - 1].Times) / (at[i].Times - at[i - 1].Times); return at[^1].Rate;
    }
}
