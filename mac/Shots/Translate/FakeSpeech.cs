using Arctolite.UI.Apps.AI;

namespace Arctolite.Checks;

/// <summary>
/// Pretend ears and voices: no microphone is opened and nothing sounds. <see cref="Hear"/> is somebody speaking; what's
/// "said" is written down and takes a few milliseconds a word. A tenth of a second of sound passes every 15 ms.
/// </summary>
sealed class FakeSpeech : ISpeechSystem, IEar
{
    public Access Microphone { get; set; } = Access.NotAsked; public Access Recognition { get; set; } = Access.NotAsked; public Access Answer = Access.Yes; public int AskedFor;
    public Task<Access> AskAsync(bool microphone) { AskedFor++; if (microphone) Microphone = Answer; else Recognition = Answer; return Task.FromResult(Answer); }
    public List<HeardLanguage> Known = [new("de-DE", false), new("en-GB", true), new("en-US", true), new("es-ES", true), new("fr-FR", false), new("ja-JP", false)];
    public Task<IReadOnlyList<HeardLanguage>> LanguagesAsync() => Task.FromResult<IReadOnlyList<HeardLanguage>>(Known); public bool OnThisMac(string l) => Known.Any(k => k.Id == l && k.Here);

    // ───────── the ear
    readonly DispatcherTimer _air = new() { Interval = TimeSpan.FromMilliseconds(15) }; public bool Open; public int Opened; public string Language = ""; public bool EchoPossible = true; bool _loud, _listens; string _heard = "";
    public FakeSpeech() { _air.Tick += (_, _) => { if (!Still) Level?.Invoke(_loud ? 2600 : 70, 100); }; }
    /// <summary>No time passes for the microphone (while a picture is taken).</summary>
    public bool Still;
    public IEar Ear => this; public bool CancelsEcho { get; private set; } public event Action<double, int>? Level; public event Action<EarWords>? Words; public event Action<string>? Nothing; public event Action<string>? Broken;
    public Task OpenAsync(string language, bool cancelEcho) { Open = true; Opened++; Language = language; CancelsEcho = cancelEcho && EchoPossible; _air.Start(); return Task.CompletedTask; }
    public Task CloseAsync() { Open = _listens = false; _air.Stop(); return Task.CompletedTask; }
    public void Listen() { _listens = true; _heard = ""; } public void Drop() => _listens = false;
    public void Finish() { if (!_listens) return; _listens = false; var h = _heard; Dispatcher.UIThread.Post(() => { if (h.Length > 0) Words?.Invoke(new(h, true, true)); else Nothing?.Invoke("kAFAssistantErrorDomain 1110\tNo speech detected"); }); }
    public void Unplug() => Broken?.Invoke("It was unplugged.");
    /// <summary>Somebody speaks: louder than the room, a word at a time.</summary>
    public async Task Hear(string text, int wordMs = 45, bool partEnds = false, bool anew = false) { _loud = true; if (anew) _heard = ""; await Task.Delay(75); foreach (var w in text.Split(' ')) { _heard = (_heard + " " + w).Trim(); if (_listens) Words?.Invoke(new(_heard, false, false)); await Task.Delay(wordMs); } _loud = false; if (partEnds && _listens) Words?.Invoke(new(_heard, false, true)); }

    // ───────── the voice
    public readonly List<(string Text, string Voice, double Speed)> Said = []; int _hush; Task _saying = Task.CompletedTask; public int WordMs = 12;
    public IReadOnlyList<MacVoice> Voices { get; } = [new("com.apple.voice.compact.en-US.Samantha", "Samantha", "en-US", 1), new("com.apple.eloquence.en-US.Eddy", "Eddy", "en-US", 1), new("com.apple.speech.synthesis.voice.Fred", "Fred", "en-US", 1), new("com.apple.voice.premium.en-US.Zoe", "Zoe (Premium)", "en-US", 3), new("com.apple.voice.enhanced.en-GB.Kate", "Kate (Enhanced)", "en-GB", 2), new("com.apple.voice.compact.en-GB.Daniel", "Daniel", "en-GB", 1), new("com.apple.voice.compact.es-ES.Monica", "Mónica", "es-ES", 1), new("com.apple.voice.enhanced.es-MX.Paulina", "Paulina (Enhanced)", "es-MX", 2), new("com.apple.voice.compact.de-DE.Anna", "Anna", "de-DE", 1), new("com.apple.voice.compact.fr-FR.Thomas", "Thomas", "fr-FR", 1), new("com.apple.voice.compact.ja-JP.Kyoko", "Kyoko", "ja-JP", 1)];
    public Task<IReadOnlyList<MacVoice>> ReadVoicesAsync() => Task.FromResult(Voices); public string UsualVoice(string l) => l.StartsWith("en") ? "com.apple.voice.compact.en-US.Samantha" : ""; public string LanguageOf(string t) => t.Contains(" der ") || t.Contains(" und ") ? "de" : "en";
    public event Action<Spoken, long, int, int>? Told;
    public void Say(long n, string text, string voice, double speed, double pitch) { Said.Add((text, voice, speed)); int h = _hush; var before = _saying; _saying = Go(); async Task Go() { await before; if (h != _hush) return; Told?.Invoke(Spoken.Began, n, -1, 0); int at = 0; foreach (var w in text.Split(' ')) { if (h != _hush) return; Told?.Invoke(Spoken.Word, n, at, w.Length); at += w.Length + 1; await Task.Delay(WordMs); } if (h == _hush) Told?.Invoke(Spoken.Done, n, -1, 0); } }
    public void Play(long n, byte[] sound) { }
    public void Hush() => _hush++;
    public string AllSaid => string.Join(" ", Said.Select(s => s.Text));
}
