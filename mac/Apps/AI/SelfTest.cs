using System.Diagnostics;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// "ArctoliteAI --self-test folder [sound.aiff]": without a window, a microphone or a sound, shows that the packaged
/// (trimmed) program still reads its files and that Apple's speech library answers. With a sound file, that is "heard" in
/// place of the microphone, and its words are recognised if macOS already allows this app to do so (it isn't asked here).
/// </summary>
static class SelfTest
{
    public static int Run(string folder, string? sound)
    {
        Storage.AppsRoot = folder; int bad = 0; void Is(bool ok, string what, string? why = null) { if (!ok) bad++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(why is null ? "" : " (" + why + ")")}"); }
        AppHost.Save(AIApp.Info, new AIWindowPrefs { Voice = "v", QuickMods = 7, StayInMenuBar = true }, "window.json"); Is(AppHost.Load<AIWindowPrefs>(AIApp.Info, "window.json") is { Voice: "v", QuickMods: 7, StayInMenuBar: true, InterruptByTalking: true }, "the window's settings");
        // 1.2: its new files survive trimming, and a tool server's words are read. Nothing of the person's is touched: the folder is a temporary one.
        var m = new AIMemory { Notes = MemoryBook.Add([], "I'm vegetarian", DateTimeOffset.Now)! }; m.Save(); AIMemory.Forget(); Is(AIMemory.Now is { On: true, Notes: [{ Text: "I'm vegetarian" }] }, "the memory");
        AIProjects.Now.All.Clear(); AIProjects.Now.All.Add(new AIProject { Folder = "Trip", Instructions = "Yen", Files = ["/a.txt"] }); AIProjects.Now.Save(); AIProjects.Forget(); Is(AIProjects.Now.Of("trip") is { Instructions: "Yen", Files.Count: 1 }, "the projects");
        ToolServers.Now.Servers.Clear(); ToolServers.Now.Servers.Add(new ToolServer { Name = "Echo", Command = "/usr/bin/true", Allowed = { ["a"] = "b" } }); ToolServers.Save(); ToolServers.Forget(); Is(ToolServers.Now is { On: false, Servers: [{ Name: "Echo", Allowed.Count: 1 }] }, "the tool servers, off");
        FoundModels.Join(); FoundModels.Add(new AIModelInfo("hf:a/b/c.gguf", "C", "x", new AIAsset("c.gguf", "https://huggingface.co/a/b/resolve/main/c.gguf", 1, new string('a', 64), "models"), null, 1, ThinkingSupport.None, "MIT", "https://huggingface.co/a/b", 8192)); FoundModels.Forget(); FoundModels.Join(); Is(ModelCatalog.Find("hf:a/b/c.gguf") is { Name: "C", License: "MIT" }, "the models found"); FoundModels.Remove("hf:a/b/c.gguf");
        MacEngine.Prepare(); Is(FoundModels.EngineKnows("gemma4") && !FoundModels.EngineKnows("no-such-kind"), "which kinds of model the engine knows");
        ArctoliteApps.OpenStandIn = (_, a) => Is(a is not null && AskAI.Read(a) is { Title: "T", Text: "Hello", Question: "Why?" }, "a question from another app"); AskAI.Ask("T", "Hello", "Why?");
        try
        {
            var mac = new MacSpeech(); var t = Stopwatch.StartNew(); Is(mac.Voices.Count > 0, "voices", $"{mac.Voices.Count}, {t.ElapsedMilliseconds} ms"); t.Restart(); var all = mac.LanguagesAsync().GetAwaiter().GetResult();
            Is(all.Count > 20, "languages", $"{all.Count}, on this Mac: {string.Join(' ', all.Where(l => l.Here).Select(l => l.Id))}, {t.ElapsedMilliseconds} ms");
            Is(mac.LanguageOf("Der Zug nach München fährt heute leider zehn Minuten später ab.") == "de" && mac.LanguageOf("The train to Munich leaves ten minutes late today.") == "en", "the language of a text"); Is(mac.UsualVoice("en-US").Length > 0, "macOS' own choice of voice");
            var v = VoicePick.For("en", "", "en-US", mac.Voices, mac.UsualVoice); Is(v is not null, "the voice for English", v?.Name); Console.WriteLine($"     microphone: {mac.Microphone}, speech recognition: {mac.Recognition}");
            if (sound is not null) Hear(mac, Is);
            if (Environment.GetEnvironmentVariable("VOICES_SAY") == "1" && Environment.GetEnvironmentVariable("ARCTOLITE_SILENT") == "1") Aloud(mac, Is);
            Voices(folder, Is);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Is(false, "the speech library", e.Message); }
        return bad == 0 ? 0 : 1;
    }

    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern int CFRunLoopRunInMode(nint mode, double seconds, byte one);
    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern nint CFStringCreateWithCString(nint a, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string s, uint e);
    /// <summary>Two sentences with each sort of voice, all the way to the loudspeaker but at volume nought: in order, each to its end; and stopping stops.</summary>
    static void Aloud(MacSpeech mac, Action<bool, string, string?> Is)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal)); var mode = CFStringCreateWithCString(0, "kCFRunLoopDefaultMode", 0x08000100); var l = new List<(string What, long N, double At)>(); var t = Stopwatch.StartNew(); mac.Told += (k, n, _, _) => { lock (l) if (k != Spoken.Word) l.Add((k.ToString(), n, t.Elapsed.TotalSeconds)); };
        void Turn(Func<bool> until, double most) { double end = t.Elapsed.TotalSeconds + most; while (!until() && t.Elapsed.TotalSeconds < end) { Dispatcher.UIThread.RunJobs(); CFRunLoopRunInMode(mode, 0.02, 0); } } int Ended() { lock (l) return l.Count(x => x.What != "Began"); } long n = 0;
        foreach (var v in new[] { MacVoice.Own, MacVoice.Own, "kokoro:af_heart", "piper:en_US-ljspeech-medium" })
        {
            lock (l) l.Clear(); mac.Say(++n, "The first one is short.", v, 1, 1); mac.Say(++n, "And this is the second.", v, 1, 1); Turn(() => Ended() == 2, 15); string s; lock (l) s = string.Join(", ", l.Select(x => $"{x.What} {x.N} at {x.At:0.0}"));
            Is(l.Count == 4 && l[0].N == n - 1 && l[1].N == n - 1 && l[2].N == n && l[3].N == n && l[1].At - l[0].At > 0.9 && l[3].At - l[2].At > 0.9, v + " reads two sentences in order", s);
            lock (l) l.Clear(); mac.Say(++n, "This one is broken off.", v, 1, 1); mac.Say(++n, "So this is never heard.", v, 1, 1); Turn(() => { lock (l) return l.Count > 0; }, 8); mac.Hush(); int had; lock (l) had = l.Count; Turn(() => false, 1.5); lock (l) Is(l.Count(x => x.What == "Began") == 1, v + " stops at once", string.Join(", ", l.Select(x => $"{x.What} {x.N}")));
        }
        SynchronizationContext.SetSynchronizationContext(null);
    }

    /// <summary>Downloaded voices in this folder each make a sentence (written beside them, not played). With VOICES_GET=key, that one is fetched first, over the internet.</summary>
    static void Voices(string folder, Action<bool, string, string?> Is)
    {
        foreach (var key in (Environment.GetEnvironmentVariable("VOICES_GET") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            try { var t = Stopwatch.StartNew(); bool ok = (key == NaturalVoices.HdKey ? NaturalVoices.GetHd() : NaturalVoices.Get(VoiceCatalog.Find(key)!)).GetAwaiter().GetResult(); Is(ok, "fetched " + key, $"{t.Elapsed.TotalSeconds:0} s"); } catch (Exception e) { Is(false, "fetched " + key, e.ToString()); }
        foreach (var v in NaturalVoices.Here().Where(v => !v.Id.StartsWith(VoiceOption.KokoroPrefix) || v.Name is "Heart" or "Michael" or "Emma").ToList())
            try { var t = Stopwatch.StartNew(); var b = NaturalVoices.Speak(v.Id, v.Language.StartsWith("de") ? "Guten Morgen. Heute ist ein schöner Tag in München." : "Good morning. The train to London leaves at ten.", 1, () => false).GetAwaiter().GetResult()!; File.WriteAllBytes(Path.Combine(folder, v.Name + ".wav"), b); double s = (b.Length - 44) / 2.0 / BitConverter.ToInt32(b, 24); Is(s is > 1.5 and < 9, "speaks: " + v.Name, $"{s:0.0} s of sound in {t.ElapsedMilliseconds} ms"); } catch (Exception e) { Is(false, "speaks: " + v.Name, e.Message); }
        if (NaturalVoices.Here().FirstOrDefault(v => v.Id.StartsWith(VoiceOption.PiperPrefix)) is { } hurt && Environment.GetEnvironmentVariable("VOICES_HURT") == "1")
        {
            var f = Directory.GetFiles(NaturalVoices.Dir, "*.onnx").First(x => Path.GetFileName(x).StartsWith(VoiceCatalog.FileSafe(hurt.Id[VoiceOption.PiperPrefix.Length..]))); var was = File.ReadAllBytes(f); string? said = null; File.WriteAllBytes(f, was[..(was.Length / 2)]);
            if (NaturalVoices.Here().FirstOrDefault(v => v.Id != hurt.Id && v.Id.StartsWith(VoiceOption.PiperPrefix)) is { } other) NaturalVoices.Speak(other.Id, "One.", 1, () => false).GetAwaiter().GetResult();
            try { NaturalVoices.Speak(hurt.Id, "One.", 1, () => false).GetAwaiter().GetResult(); } catch (Exception e) { said = e.Message; } File.WriteAllBytes(f, was); Is(said is not null, "a damaged voice is an error, not the end", said);
        }
        NaturalVoices.Close();
    }

    static void Hear(MacSpeech mac, Action<bool, string, string?> Is)
    {
        int frames = 0; double loudest = 0, ms = 0; string? words = null, trouble = null; var done = false; mac.Level += (r, n) => { frames++; ms += n; loudest = Math.Max(loudest, r); };
        var open = mac.OpenAsync("en-US", false); void Wait(Func<bool> until, int most) { var t = Stopwatch.StartNew(); while (!until() && t.ElapsedMilliseconds < most) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); } }
        Wait(() => open.IsCompleted, 5000); if (open.Exception is { } e) { Is(false, "hears a sound file", e.GetBaseException().Message); return; }
        if (mac.Recognition != Access.Yes) { Wait(() => ms > 2500, 5000); mac.CloseAsync().Wait(); Is(loudest > 300, "hears a sound file", $"{frames} pieces, {ms:0} ms, loudest {loudest:0}"); Console.WriteLine("     words: not tried, macOS hasn't been asked"); int n = frames; Wait(() => false, 300); Is(frames == n, "and nothing once it's closed", null); return; }
        string? whole = null; var l = new Listener(mac, VadSettings.Dictation); mac.CloseAsync().Wait(); l.Partial += p => { if (words != p) Console.WriteLine("     … " + p); words = p; }; l.Utterance += u => { whole = u; done = true; }; l.Silence += () => done = true; l.Failed += x => { trouble = x.Title + ": " + x.Message; done = true; };
        var o = l.OpenAsync("en-US", false); Wait(() => o.IsCompleted, 5000); l.SetMode(ListenMode.Listen); Wait(() => done, 40_000); l.CloseAsync().Wait(); Is(!string.IsNullOrEmpty(whole), "recognises what's said in it", whole ?? trouble ?? "nothing");
    }
}
