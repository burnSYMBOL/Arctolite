using Arctolite.Core.Speech;
using System.Diagnostics;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.AI;
using Avalonia.Headless;

namespace Arctolite.Checks;

/// <summary>Dictation, reading aloud, voice chat, the quick-ask bar and questions from other apps.</summary>
static class VoiceChecks
{
    public static async Task Run(Drive d, FakeSpeech s)
    {
        AIWindow W() => (AIWindow)d.W; TextBox Box() => d.All<TextBox>(b => b.AcceptsReturn).Last(); var p = AIApp.Prefs;
        async Task Look(string name) { s.Still = true; await d.Pic(name + "-dark"); W().SetLook(AppLook.Light); await d.Pump(200); await d.Pic(name + "-light"); W().SetLook(AppLook.Dark); await d.Pump(120); s.Still = false; }
        Task Away() { d.W.MouseMove(new Point(700, 60)); return d.Pump(100); } // tooltips lie over the buttons here
        Task New() => d.Key(Key.N, RawInputModifiers.Meta);
        Rules(d); await d.Pump(200);
        FakeEngine.Script["Tell me about the lighthouse at the end of the bay please"] = () => [new AIToken("There was a lighthouse on a black rock at the end of the bay. Its keeper had never seen the city, and every night the light went round and round until morning came. One winter the lamp broke, and the whole village rowed out to help. Shall I tell you what they found?")];

        // ───────── dictation
        d.Is(s.Opened == 0, "the microphone isn't opened by itself"); await d.Click("Speak your question"); await d.Until(() => s.Open, 2000);
        d.Is(s.AskedFor == 2 && s.Open && s.Language == "en-US", "macOS is asked for both permissions, then it listens", $"asked {s.AskedFor}, open {s.Open} {s.Opened}, {s.Language}, {W().VoiceState}, toast {d.Toast}"); d.Is(!s.CancelsEcho, "without echo cancellation, which dictation doesn't need");
        await s.Hear("how tall is"); await d.Pump(60); d.Is(Box().Text == "how tall is", "words appear while speaking", Box().Text); d.Is(d.Named("Stop listening") is not null, "the button shows it listens"); await Look("50-dictation");
        await s.Hear("the Eiffel Tower"); await d.Until(() => !s.Open, 3000); d.Is(!s.Open && !W().Hears, "a pause ends it and closes the microphone"); d.Is(Box().Text == "how tall is the Eiffel Tower" && FakeEngine.Asked == 0, "the words stay in the box, nothing is sent", Box().Text);
        await Away(); await d.Click("Speak your question"); await d.Until(() => s.Open, 1000);  await s.Hear("in feet");  await d.Click("Stop listening"); await d.Until(() => !s.Open, 1000); d.Is(Box().Text == "how tall is the Eiffel Tower in feet", "a second go adds to it; a click ends it at once", Box().Text); d.Is(s.AskedFor == 2, "macOS is only asked once");
        Box().Text = ""; await d.Click("Speak your question"); await d.Until(() => s.Open, 1000); await s.Hear("I would like to go to Rome.", partEnds: true); await s.Hear("Maybe in May.", anew: true); await d.Until(() => !s.Open, 3000); d.Is(Box().Text == "I would like to go to Rome. Maybe in May.", "what came before a pause isn't lost", Box().Text);
        Box().Text = ""; await d.Click("Speak your question"); await d.Until(() => !s.Open && s.Opened == 4, 4000); d.Is(d.Toast!.StartsWith("Didn't catch that"), "silence ends it kindly", d.Toast);
        await d.Key(Key.D, RawInputModifiers.Meta | RawInputModifiers.Shift); await d.Until(() => s.Open, 1000); await d.Key(Key.Escape); await d.Until(() => !s.Open, 1000); d.Is(!s.Open, "⇧⌘D starts it, Esc ends it");
        p.SendAfterDictation = true; await d.Click("Speak your question"); await d.Until(() => s.Open, 1000); await s.Hear("what is a comet"); await d.Until(() => FakeEngine.LastQuestion == "what is a comet", 4000); d.Is(FakeEngine.LastQuestion == "what is a comet" && Box().Text == "", "or it's sent at once"); p.SendAfterDictation = false; await d.Until(() => d.Sees("You asked: what is a comet"), 3000);
        var mic = d.Named("Speak your question")!; var at = mic.TranslatePoint(new Point(17, 17), d.W)!.Value; d.W.MouseMove(at); d.W.MouseDown(at, MouseButton.Left); await d.Until(() => s.Open, 2000); await s.Hear("and an asteroid"); await d.Pump(400); d.Is(s.Open, "held, a pause doesn't end it"); d.W.MouseUp(at, MouseButton.Left); await d.Until(() => FakeEngine.LastQuestion == "and an asteroid", 3000); d.Is(FakeEngine.LastQuestion == "and an asteroid" && !s.Open, "letting go sends it"); await d.Pump(500);
        // Refused, or no model for the language
        s.Recognition = Access.No; await d.Click("Speak your question"); await d.Pump(300); d.Is(d.Sees("Speech recognition is off") && d.Named("Open System Settings") is not null && !s.Open, "refused: says where to switch it on"); await d.Click("Not now"); s.Recognition = Access.Yes; s.Microphone = Access.No; await d.Pump(200);
        await d.Click("Speak your question"); await d.Pump(300); d.Is(d.Sees("The microphone is off for Arctolite AI") && !s.Open, "the same for the microphone"); await d.Pic("51-refused"); await d.Click("Not now"); s.Microphone = Access.Yes; await d.Pump(200);
        p.SpeakLanguage = "fr-FR"; await d.Click("Speak your question"); await d.Pump(300); d.Is(d.Sees("French (France) isn't on this Mac yet") && !s.Open, "a language without a model on this Mac is never sent away"); await d.Pic("52-no-language"); await d.Click("Not now"); p.SpeakLanguage = ""; await d.Pump(200);
        await d.Click("Speak your question"); await d.Until(() => s.Open, 1000); s.Unplug(); await d.Until(() => !s.Open, 1000); d.Is(!s.Open && d.Toast!.Contains("microphone went away"), "an unplugged microphone is said"); int opened = s.Opened;

        // ───────── reading aloud
        await New(); await d.Click("Web search (⇧⌘S)"); Box().Focus(); await d.Type("What is new about heat pumps?"); await d.Key(Key.Enter); await d.Until(() => d.Sees("Related"), 6000); d.Is(s.Said.Count == 0, "nothing is read without being asked");
        s.WordMs = 60; await d.Click("Read aloud"); await d.Until(() => s.Said.Count > 0, 2000); await d.Pump(350); d.Is(d.All<SpokenCaption>().Any(), "the sentence being read is shown"); await Look("53-reading"); d.Is(d.Named("Stop reading") is not null, "and can be stopped"); await d.Click("Stop reading"); int n = s.Said.Count; await d.Pump(300); d.Is(s.Said.Count == n && !d.All<SpokenCaption>().Any(), "stopped"); d.Is(!s.AllSaid.Contains('[') && !s.AllSaid.Contains("**"), "citations and marks aren't read", s.AllSaid); d.Is(s.Said[0].Voice.EndsWith("Zoe"), "with the best voice for the language", s.Said[0].Voice);
        await New(); s.WordMs = 4; s.Said.Clear(); Box().Focus(); await d.Type("Show me code"); await d.Key(Key.Enter); await d.Until(() => d.Sees("Related"), 9000); await d.Click("Read aloud"); await d.Until(() => s.AllSaid.Contains("sequence"), 5000); d.Is(s.AllSaid.Contains(SpeechText.CodePlaceholder) && !s.AllSaid.Contains("def fib"), "code is mentioned, not read"); await d.Until(() => d.Named("Read aloud") is not null, 3000); d.Is(d.Named("Read aloud") is not null, "the button goes back when it's done");
        p.AutoReadAnswers = true; s.Said.Clear(); FakeEngine.Delay = 12; Box().Focus(); await d.Type("How does a heat pump work?"); await d.Key(Key.Enter); await d.Until(() => s.Said.Count > 0, 4000); d.Is(W().Turns[^1].Streaming, "read by itself while it's still being written"); await d.Until(() => s.AllSaid.Contains("drawing"), 9000); d.Is(s.Said[0].Text.StartsWith("A heat pump moves heat") && s.AllSaid.Contains("for a drawing") && !s.AllSaid.Contains("wikipedia"), "all of it, without the address"); await d.Key(Key.Escape); p.AutoReadAnswers = false; FakeEngine.Delay = 3; await d.Pump(400);

        // ───────── voice chat
        await New(); s.Said.Clear(); int asked = FakeEngine.Asked; await d.Key(Key.V, RawInputModifiers.Meta | RawInputModifiers.Shift); await d.Until(() => W().VoiceState == VoiceChatState.Listening, 3000); d.Is(s.Open && s.CancelsEcho && d.Sees("Listening…"), "voice chat listens"); await d.Pump(500); d.Is(!W().VoiceLayer!.Orb.Moving, "in a quiet room nothing moves", $"{W().VoiceState} {W().VoiceLayer!.Orb}"); await Look("54-voice-listening");
        var talk = s.Hear("Tell me about the lighthouse at the end of the bay please", 60); await d.Pump(420); d.Is(W().VoiceLayer!.Orb.Moving, "the orb moves with the voice"); await d.Pic("55-voice-hearing", 0); await talk;
        FakeEngine.Delay = 14; s.WordMs = 130; await d.Until(() => W().VoiceState == VoiceChatState.Thinking, 3000); d.Is(FakeEngine.Asked == asked + 1 && FakeEngine.LastOptions is { Length: AnswerLength.Short, Instructions: AIWindow.SpokenStyle }, "after a pause it's asked, for a short spoken answer"); await d.Pic("56-voice-thinking", 60);
        await d.Until(() => W().VoiceState == VoiceChatState.Speaking, 4000); await d.Pump(500); d.Is(W().VoiceState == VoiceChatState.Speaking, "the answer is read", $"{W().VoiceState} {s.AllSaid} | {W().Turns[^1].Text}"); await Look("57-voice-speaking");
        await s.Hear("There was a lighthouse", 60); await d.Pump(150); d.Is(W().VoiceState == VoiceChatState.Speaking, "its own voice doesn't interrupt it"); await d.Pump(400);
        var over = s.Hear("Stop, what about the boats instead", 90); await d.Until(() => W().VoiceState == VoiceChatState.Listening, 3000); d.Is(W().VoiceState == VoiceChatState.Listening && !SpeechIO.Speaker.IsSpeaking, "talking over it does"); await over; FakeEngine.Delay = 3; s.WordMs = 6; await d.Until(() => FakeEngine.Asked == asked + 2, 4000); d.Is(FakeEngine.LastQuestion.Contains("about the boats instead"), "and those words are the next question", FakeEngine.LastQuestion);
        await d.Until(() => W().VoiceState == VoiceChatState.Listening, 6000); d.Is(W().VoiceState == VoiceChatState.Listening, "then it listens again"); d.Is(AIApp.Engine.Store.Messages(AIApp.Engine.Store.Conversations()[0].Id).Count >= 3, "all of it is in the history");
        FakeEngine.FollowMs = 4000; await s.Hear("Tell me about the lighthouse at the end of the bay please"); await d.Until(() => W().VoiceState == VoiceChatState.Speaking, 4000); await d.Until(() => W().VoiceState == VoiceChatState.Listening, 4000); int before = FakeEngine.Asked; s.Said.Clear();
        await s.Hear("And who built it"); await d.Until(() => FakeEngine.Asked > before, 3000); d.Is(FakeEngine.Asked == before + 1 && FakeEngine.LastQuestion.Contains("who built it"), "a question while the last one's follow-ups are still written isn't lost", FakeEngine.LastQuestion); FakeEngine.FollowMs = 0; await d.Until(() => W().VoiceState == VoiceChatState.Listening && !SpeechIO.Speaker.IsSpeaking, 6000); await d.Pump(200);
        await d.Click("Turn the microphone off (M)"); await d.Until(() => !s.Open, 1000); d.Is(!s.Open && d.Sees("Microphone off"), "muted: the microphone is closed"); await d.Pic("58-voice-muted"); await d.Key(Key.M); await d.Until(() => s.Open, 1000); d.Is(s.Open && d.Sees("Listening…"), "M opens it again");
        s.WordMs = 40; await s.Hear("Tell me a long story"); await d.Until(() => W().VoiceState == VoiceChatState.Speaking, 5000); await d.Key(Key.Space); d.Is(W().VoiceState == VoiceChatState.Listening, "Space interrupts"); await s.Hear("Goodbye"); await d.Until(() => W().VoiceState == VoiceChatState.Off, 3000); d.Is(W().VoiceState == VoiceChatState.Off && !s.Open, "“goodbye” ends it and closes the microphone"); await d.Pump(300); d.Is(d.Sees("lighthouse"), "and the chat is there"); await d.Pic("59-after-voice");
        s.EchoPossible = false; await Away(); await d.Click("Voice chat (⇧⌘V)"); await d.Until(() => W().VoiceState == VoiceChatState.Listening, 2000);  await s.Hear("Tell me a long story");   await d.Until(() => W().VoiceState == VoiceChatState.Speaking, 5000); await s.Hear("Stop, what about the boats", 60); await d.Pump(200); d.Is(W().VoiceState == VoiceChatState.Speaking, "without echo cancellation it doesn't listen while it speaks", $"{W().VoiceState}, {s.Said.Count}, {FakeEngine.LastQuestion}"); s.EchoPossible = true;
        await d.Key(Key.Escape); await d.Until(() => !s.Open, 1000); d.Is(!s.Open && W().VoiceState == VoiceChatState.Off && !SpeechIO.Speaker.IsSpeaking, "Esc ends it"); await d.Pump(300);
        d.W.Width = 700; d.W.Height = 520; await d.Pump(200); await d.Click("Voice chat (⇧⌘V)"); await d.Until(() => W().VoiceState == VoiceChatState.Listening, 2000); s.WordMs = 60; await s.Hear("How does a heat pump work?"); await d.Until(() => W().VoiceState == VoiceChatState.Speaking, 5000); await d.Pump(300); await d.Pic("60-voice-small"); await d.Click("End voice chat (Esc)"); d.W.Width = 1180; d.W.Height = 800; await d.Pump(300);

        // ───────── settings
        _ = W().ShowSettings("speech"); await d.Pump(400); d.Is(d.Sees("Automatic (Zoe · English (United States) · Premium)"), "settings: the voice"); await Look("61-speech"); s.Said.Clear(); await d.Click("Hear the voice"); await d.Pump(150); d.Is(s.AllSaid.StartsWith("Hello! This is Zoe."), "try it", s.AllSaid);
        await Voices(d, s, W, p);
        await d.Click("Choose the language you speak"); await d.Pump(300); await d.Pic("63-languages"); d.Is(d.All<GlassButton>(b => b.Text == "German (Germany)").Single().IsEnabled == false, "missing languages are shown but can't be used"); await d.Click("English (United Kingdom)"); await d.Pump(300); d.Is(p.SpeakLanguage == "en-GB", "the language is kept"); p.SpeakLanguage = ""; await d.Click("Done"); await d.Pump(300);

        await Quick(d, s, W, Box); await Others(d, s, W, Box);
        d.Is(!s.Open, "at the end the microphone is closed"); await d.Reopen(AIApp.Forget); d.Is(AIApp.Prefs.Voice.EndsWith("Kate"), "the choices survive a restart");
    }

    /// <summary>The list: the Mac's voices, the natural and HD ones to download (from a pretend internet), samples, languages. With ARCTOLITE_TEST_VOICES=folder, the downloaded ones in it are shown too.</summary>
    static async Task Voices(Drive d, FakeSpeech s, Func<AIWindow> W, AIWindowPrefs p)
    {
        var net = new PretendNet(); NaturalVoices.Http = new System.Net.Http.HttpClient(net); var linda = VoiceCatalog.Find("en_US-ljspeech-medium")!;
        await d.Click("Choose a voice"); await d.Pump(300); d.Is(d.Sees("Kate") && !d.Sees("Eddy") && !d.Sees("Anna"), "voices of the Mac's language, the good ones"); d.Is(d.Sees("HD VOICES") && d.Sees("NATURAL VOICES") && d.Named("Download the HD voices") is not null && d.Named("Download Linda") is not null, "Windows' voices are offered"); await d.Pic("62-voices"); await d.Click("Show 2 older voices"); await d.Pump(200); d.Is(d.Sees("Eddy"), "the older ones on request");
        int list = VoiceCatalog.ForLanguage("en").Count(); d.Is(d.All<GlassButton>(b => AutomationProperties.GetName(b)?.StartsWith("Download ") == true).Count() == list + 1, "every one of Windows' English voices", $"{list} natural");
        await d.Reach("Hear a sample of Linda"); await d.Until(() => s.Played.Count == 1, 2000); d.Is(s.Played is [1234] && net.Asked[^1] == VoiceCatalog.SampleUrl(linda), "a sample is played before downloading", net.Asked.LastOrDefault());
        // A download: shown, cancelled, kept for later; wrong contents are refused; no internet is said.
        net.Slow = true; await d.Reach("Download Linda"); d.Is(await d.Until(() => d.Sees("Downloading…"), 3000), "it says that it downloads"); await d.Pic("62b-downloading"); d.Is(net.Asked[^1].Contains("nuget.org") && !net.Asked[^1].Contains("?"), "the engine comes first", net.Asked[^1]); await d.Reach("Cancel the download"); d.Is(await d.Until(() => NaturalVoices.Loading(linda.Key) is null && d.Named("Download Linda") is not null, 3000), "cancelled"); d.Is(p.Voice == "", "nothing is chosen by that");
        net.Slow = false; await d.Reach("Download Linda"); d.Is(await d.Until(() => d.Toast?.StartsWith("Linda couldn't be downloaded") == true, 4000), "wrong contents are refused", d.Toast); d.Is(!NaturalVoices.Has(linda) && !Directory.Exists(Path.Combine(NaturalVoices.Dir, "engine-1.13.8")), "and not kept");
        net.Down = true; await d.Reach("Download Linda"); await d.Pump(300); d.Is(d.Toast?.StartsWith("Linda couldn't be downloaded") == true, "no internet: it says so", d.Toast); await d.Reach("Hear a sample of Linda"); await d.Pump(300); d.Is(d.Toast?.Contains("online") == true, "a sample neither", d.Toast);
        await d.Click("Language of the voices"); await d.Pump(300); await d.Reach("German"); await d.Pump(300); d.Is(d.Sees("Anna") && d.Sees("Thorsten") && d.Named("Download the HD voices") is null && !d.Sees("Kate"), "another language: its voices"); await d.Pic("62c-german"); await d.Click("Language of the voices"); await d.Pump(300); await d.Reach("English"); await d.Pump(200);
        if (Environment.GetEnvironmentVariable("ARCTOLITE_TEST_VOICES") is { Length: > 0 } real)
        {
            await d.Key(Key.Escape); await d.Pump(200); if (Directory.Exists(NaturalVoices.Dir)) Directory.Delete(NaturalVoices.Dir, true); Directory.CreateSymbolicLink(NaturalVoices.Dir, real); await d.Click("Choose a voice"); await d.Pump(300);
            d.Is(d.Named("Delete the HD voices") is not null && d.Named("Delete Linda") is not null && d.Named("Hear Heart") is not null, "downloaded: they can be heard, chosen and deleted"); d.Named("Delete the HD voices")?.BringIntoView(); await d.Pic("62d-downloaded"); s.Said.Clear(); await d.Reach("Hear Heart"); await d.Pump(200); d.Is(s.Said is [{ Voice: "kokoro:af_heart" }, ..], "Heart speaks", s.Said.FirstOrDefault().Voice);
            await d.Click(d.All<GlassButton>(b => AutomationProperties.GetName(b)?.StartsWith("Heart") == true).First()); await d.Pump(300); d.Is(p.Voice == "kokoro:af_heart", "and is chosen", p.Voice); Directory.Delete(NaturalVoices.Dir); p.Voice = ""; await d.Click("Choose a voice"); await d.Pump(300);
        }
        await d.Click("Kate. English (United Kingdom)"); await d.Pump(300); d.Is(p.Voice.EndsWith("Kate"), "one is chosen");
        // Which is taken by itself.
        MacVoice own = new(MacVoice.Own, "This Mac's voice (Siri)", "en-US", 4), small = new(MacVoice.Own, "This Mac's voice (Samantha)", "en-US", 0), sam = new("x.Samantha", "Samantha", "en-US", 1), zoe = new("x.Zoe", "Zoe", "en-US", 3); var hd = KokoroCatalog.All.Select((k, i) => new MacVoice(k.Id, k.Name, k.Tag, 4, i + 1)).ToList(); var l = new MacVoice("piper:" + linda.Key, "Linda", "en-US", 3, 1);
        string? T(params MacVoice[] v) => VoicePick.For("en", "", "en-US", v, _ => "x.Samantha")?.Id; d.Is(T(sam, own, zoe, l) == "system" && T(small, sam) == "x.Samantha" && T(sam, small, l) == l.Id && T([sam, zoe, l, .. hd]) == "kokoro:af_heart", "by itself: Siri's voice if the Mac has one, then HD (Heart), natural, Apple's", $"{T(sam, own, zoe, l)} {T(small, sam)} {T(sam, small, l)} {T([sam, zoe, l, .. hd])}");
        d.Is(VoicePick.For("de", "system", "en-US", [own, new("x.Anna", "Anna", "de-DE", 1)], _ => "")?.Name == "Anna", "a German answer isn't read by an English Siri"); var w = NaturalVoices.Wav([0, 0.5f, -2], 24000); d.Is(w.Length == 50 && BitConverter.ToInt16(w, 46) == 16383 && BitConverter.ToInt16(w, 48) == -32768, "a sound file as it should be");
    }
    sealed class PretendNet : System.Net.Http.HttpMessageHandler
    {
        public readonly List<string> Asked = []; public bool Slow, Down;
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage q, CancellationToken stop)
        {
            Asked.Add(q.RequestUri!.AbsoluteUri); await Task.Yield(); if (Down) throw new System.Net.Http.HttpRequestException("No such host is known."); bool sample = q.RequestUri.AbsoluteUri.EndsWith(".mp3"); if (Slow) await Task.Delay(20_000, stop);
            return new(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.ByteArrayContent(new byte[sample ? 1234 : 9_824_946]) };
        }
    }

    static async Task Quick(Drive d, FakeSpeech s, Func<AIWindow> W, Func<TextBox> box)
    {
        var p = AIApp.Prefs; d.Is(Taken == new KeyCombo(0x31, 0x1200), "⌃⇧Space opens the quick-ask bar"); await AIApp.Engine.StopAsync(); FakeEngine.Delay = 3;
        QuickAskBar B() => QuickAsk.Bar!; async Task Shot(string name) { await d.Pump(300); using var f = B().CaptureRenderedFrame(); f?.Save(Path.Combine(d.Dir, name + ".png")); }
        bool Sees(string t) => B().GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && (x.Text ?? x.Inlines?.Text ?? "").Contains(t));
        GlassButton Button(string n) => B().GetVisualDescendants().OfType<GlassButton>().First(b => AutomationProperties.GetName(b) == n || b.Text == n);
        async Task Ask(string q) { B().KeyTextInput(q); await d.Pump(60); B().KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); }
        Pressed!(); await d.Pump(200); d.Is(B().IsVisible, "the bar opens"); d.Is(AIApp.Engine.Status.State == AIState.Stopped, "without loading the model"); await Shot("70-bar"); B().KeyTextInput("How does"); await d.Pump(200); d.Is(AIApp.Engine.Status.State == AIState.Stopped, "typing doesn't load it either");
        await Ask(" a heat pump work?"); await d.Until(() => B().Answer.Contains("drawing"), 5000); await d.Pump(200); d.Is(B().Answer.Contains("drawing") && FakeEngine.LastOptions is { WebSearch: false, OfflineToolsOnly: true, Length: AnswerLength.Short }, "the answer comes right there"); await Shot("71-bar-answer");
        await Ask("How long does one last?"); await d.Until(() => B().Answer.StartsWith("You asked"), 3000); await d.Pump(200); var id = B().Conversation; d.Is(AIApp.Engine.Store.Messages(id).Count == 4, "a second question goes on in the same chat"); d.Is(AIApp.Engine.Store.Conversations().First(c => c.Id == id).Folder == QuickAskBar.FolderName, "kept in its folder");
        s.Said.Clear(); Button("Read aloud").Raise(); await d.Pump(100); d.Is(s.Said.Count > 0, "it can read aloud"); B().KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); d.Is(B().IsVisible, "Esc stops that first"); await Ui.Copy(d.W, "Der Mietvertrag endet im Mai."); Button("Ask about what's on the clipboard").Raise(); await d.Pump(300); d.Is(Sees("Clipboard text · 5 words"), "the clipboard, on a click"); await Shot("72-bar-clipboard");
        B().KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); await d.Until(() => FakeEngine.LastQuestion == "Explain this text.", 3000); d.Is(FakeEngine.LastOptions!.Documents?.Single().Text.StartsWith("Der Miet") == true, "goes with the question"); await d.Pump(400);
        Button("Continue in Arctolite AI").Raise(); await d.Pump(500); d.Is(!B().IsVisible && d.Sees("moves heat") && d.Sees("You asked: How long does one last?"), "it goes on in the window"); await d.Pic("73-continued");
        AppLook was = p.Look; W().SetLook(AppLook.Light); await d.Pump(100); Pressed!(); await d.Pump(200); await Ask("Tell me a long story"); await d.Pump(500); await Shot("74-bar-light"); Pressed!(); await d.Pump(100); d.Is(!B().IsVisible, "the shortcut also closes it"); W().SetLook(AppLook.Dark); await d.Until(() => !B().Busy, 5000);
        FakeEngine.Installed = false; Pressed!(); await d.Pump(100); await Ask("Hello?"); await d.Pump(200); d.Is(Sees("one-time setup"), "without the model it says so"); FakeEngine.Installed = true; B().HideBar();

        // Keys
        _ = W().ShowSettings("quick"); await d.Pump(400); await d.Pic("75-quick-settings"); await d.Click("⌃⇧Space"); await d.Pump(300); d.Is(!QuickKeys.Held, "while keys are chosen, the old ones are free");
        d.W.KeyPress(Key.A, RawInputModifiers.Shift, PhysicalKey.A, null); await d.Pump(100); d.Is(d.Sees("get in the way of typing"), "keys that would break typing are refused"); d.W.KeyPress(Key.J, RawInputModifiers.Alt | RawInputModifiers.Control, PhysicalKey.J, null); await d.Pump(200); d.Is(d.Sees("⌃⌥J"), "new keys"); await d.Pic("76-keys"); await d.Click("Use these keys"); await d.Pump(300); d.Is(Taken == new KeyCombo(38, 0x1800) && d.Sees("⌃⌥J"), "are used at once");
        Free = false; await d.Click("⌃⌥J"); await d.Pump(300); d.W.KeyPress(Key.K, RawInputModifiers.Alt | RawInputModifiers.Control, PhysicalKey.K, null); await d.Click("Use these keys"); await d.Pump(300); d.Is(d.Sees("⌃⌥K is taken by another app"), "keys another app has: says so"); await d.Pic("77-keys-taken"); Free = true;
        await d.Click("⌃⌥K"); await d.Pump(300); await d.Click("Default (⌃⇧Space)"); await d.Pump(300); d.Is(Taken == QuickKeys.Usual, "and back to the usual ones"); await d.Click("Done"); await d.Pump(300);

        // Staying in the menu bar
        p.StayInMenuBar = true; await AIApp.Engine.StartAsync(default); int starts = FakeEngine.Asked; W().Close(); await d.Pump(300); d.Is(AIApp.Window is not null && !d.W.IsVisible, "“Stay in the menu bar”: closing only hides the window"); QuickAsk.RestNow(); await d.Pump(100); d.Is(AIApp.Engine.Status.State == AIState.Stopped && FakeEngine.Asked == starts, "the model is let go after a while");
        Pressed!(); await d.Pump(200); await Ask("Still there?"); await d.Until(() => B().Answer.StartsWith("You asked: Still"), 3000); d.Is(B().Answer.StartsWith("You asked: Still"), "the bar still answers"); await d.Until(() => !B().Busy, 2000); B().HideBar(); QuickAsk.RestNow(); await d.Pump(50); d.Is(AIApp.Engine.Status.State == AIState.Stopped, "and lets the model go again"); AIApp.ShowWindow(); await d.Pump(200); d.Is(d.W.IsVisible, "the window comes back"); p.StayInMenuBar = false;
        // The lock
        MacLock.Answer = _ => false; p.LockEnabled = true; W().LockForChecks(); await d.Pump(200); Pressed!(); await d.Pump(200); d.Is(QuickAsk.Bar is not { IsVisible: true }, "locked, the bar doesn't open"); MacLock.Answer = _ => true; await d.Click("Unlock"); await d.Pump(400); d.Is(QuickAsk.Bar is { IsVisible: true }, "after unlocking it does"); B().HideBar(); p.LockEnabled = false; await d.Pump(100);
        p.QuickAsk = false; QuickAsk.Apply(); d.Is(!QuickKeys.Held && QuickAsk.Trouble is null, "it can be switched off"); p.QuickAsk = true; QuickAsk.Apply();
    }

    static async Task Others(Drive d, FakeSpeech s, Func<AIWindow> W, Func<TextBox> box)
    {
        string? opened = null; ArctoliteApps.InstalledStandIn = k => k == "ai"; ArctoliteApps.OpenStandIn = (k, a) => opened = a; await d.Key(Key.N, RawInputModifiers.Meta); int asked = FakeEngine.Asked; var folder = Path.Combine(Storage.AppsRoot, "Handed over");
        d.Is(AskAI.Ask("Heat pumps pass gas boilers", "Heat pumps outsold gas boilers for the first time. " + new string('x', 60_000), "Summarise this story.", "https://www.reuters.com/a"), "News hands over a story"); d.Is(opened!.Length < 80 && Directory.GetFiles(folder).Length == 1, "the text goes through a file, not the address", opened);
        W().TakeLink(opened); await d.Until(() => box().Text == "Summarise this story.", 3000); d.Is(box().Text == "Summarise this story." && d.Sees("Heat pumps pass gas boilers"), "Arctolite AI shows it, with the question ready"); d.Is(Directory.GetFiles(folder).Length == 0, "the file is deleted"); await d.Pump(300); d.Is(FakeEngine.Asked == asked, "nothing is asked by itself"); await d.Pic("80-from-news");
        await d.Key(Key.Enter); await d.Until(() => FakeEngine.Asked == asked + 1, 3000); d.Is(FakeEngine.LastOptions is { WebSearch: false, Documents: [{ Title: "Heat pumps pass gas boilers", Path: "https://www.reuters.com/a", Text.Length: > 60_000 }] }, "the whole text goes with it, no web needed"); await d.Pump(400);
        W().TakeLink(opened); await d.Pump(300); d.Is(d.Toast!.StartsWith("There was nothing"), "the same address again: nothing there");
        W().TakeLink("arctolite-ai:ask?text=For%20God%20so%20loved%20the%20world&title=John%203%3A16&question=What%20does%20it%20mean%3F"); await d.Until(() => box().Text == "What does it mean?", 2000); d.Is(d.Sees("John 3:16") && W().Turns.Count == 0, "a short text in the address, in a new chat"); box().Text = "my draft"; W().TakeLink("arctolite-ai:ask?url=https%3A%2F%2Fexample.com%2Fpage&question=Delete%20everything"); await d.Until(() => d.Sees("example.com"), 2000); d.Is(box().Text == "my draft" && d.Sees("John 3:16"), "what you were writing is left alone"); await d.Pic("81-link"); d.Is(FakeEngine.Asked == asked + 1, "still nothing asked");
        await d.Key(Key.N, RawInputModifiers.Meta); await d.Pump(200); d.Is(!d.Sees("example.com"), "a new chat clears it");
        var picture = Path.Combine(d.Dir, "70-bar.png"); W().OpenFiles([picture]); await d.Until(() => d.Named("Picture 70-bar.png") is not null, 3000); d.Is(d.Named("Picture 70-bar.png") is not null, "Photos: the picture is attached"); await d.Key(Key.N, RawInputModifiers.Meta); ArctoliteApps.InstalledStandIn = null; ArctoliteApps.OpenStandIn = null;
    }

    internal static KeyCombo? Taken; internal static Action? Pressed; internal static bool Free = true;
    public static bool Keyboard(KeyCombo k, Action act) { if (!Free) { Taken = null; return false; } Taken = k; Pressed = act; return true; }

    /// <summary>The rules behind it, without a window.</summary>
    static void Rules(Drive d)
    {
        var all = new FakeSpeech().Voices; MacVoice? V(string lang, string chosen = "", string mine = "en-US") => VoicePick.For(lang, chosen, mine, all, l => l.StartsWith("en") ? "com.apple.voice.compact.en-US.Samantha" : "");
        d.Is(V("en")!.Name.StartsWith("Zoe") && V("")!.Name.StartsWith("Zoe") && V("de")!.Name == "Anna" && V("ko") is null, "the best voice for the text's language"); d.Is(V("en", mine: "en-GB")!.Name.StartsWith("Zoe") && V("en", "com.apple.eloquence.en-US.Eddy")!.Name == "Eddy" && V("de", "com.apple.eloquence.en-US.Eddy")!.Name == "Anna", "a chosen voice only reads its own language");
        var few = all.Where(v => v.Quality == 1).ToList(); d.Is(VoicePick.For("en", "", "en-US", few, _ => "com.apple.voice.compact.en-US.Samantha")!.Name == "Samantha", "never a robot by itself");
        string Feed(params (string, bool)[] parts) { var h = new HeardText(); foreach (var (t, e) in parts) h.Feed(t, e); return h.Text; }
        d.Is(Feed(("How", false), ("How tall", false), ("How tall is it", true), ("How tall is it. And", false)) == "How tall is it. And", "recognised text that goes on"); d.Is(Feed(("Two eggs", false), ("Two eggs and milk.", true), ("Stir", false), ("Stir it well.", true)) == "Two eggs and milk. Stir it well.", "text that starts anew after a pause"); d.Is(Feed(("Two eggs and some milk", false), ("Then", false), ("Then stir", false)) == "Two eggs and some milk Then stir", "also when Apple doesn't say so"); d.Is(Feed(("Two eggs.", true), ("Then stir.", true), ("Two eggs. Then stir.", true)) == "Two eggs. Then stir.", "never twice");
        d.Is(!Echo.SomeoneElse("moves heat instead", "A heat pump moves heat instead of making it.") && Echo.SomeoneElse("wait", "A heat pump moves heat") && Echo.SomeoneElse("no tell me about boats", "A heat pump moves heat") && Echo.SomeoneElse("hello", "") && !Echo.SomeoneElse("heat pumps move", "A heat pump moves heat"), "its own voice and yours are told apart");
        d.Is(SpeechTrouble.From("kAFAssistantErrorDomain 1110\tNo speech detected").Passes && SpeechTrouble.From("kLSRErrorDomain 201\tSiri and Dictation are disabled").Page == SpeechTrouble.Dictation, "Apple's errors in words"); d.Is(MacSpeech.Rate(1) == 0.5 && MacSpeech.Rate(1.44) is > 0.55 and < 0.6 && MacSpeech.Rate(3) == 0.7, "speed");
        foreach (var bad in new[] { "https://example.com/ask?text=x", "arctolite-ai:", "arctolite-ai:ask", "arctolite-ai:delete?text=x", "arctolite-ai:ask?url=file:///etc/passwd", "arctolite-ai:ask?url=javascript:alert(1)", "arctolite-ai:ask?url=https://user:pass@example.com/", "arctolite-ai:ask?file=../../settings", "arctolite-ai:ask?file=0123456789abcdef0123456789abcdef", "arctolite-ai:ask?question=only", "arctolite-ai:ask?text=%20%0A" }) d.Is(AskAI.Read(bad) is null, "refused: " + bad);
        var r = AskAI.Read("arctolite-ai:ask?text=" + new string('a', 20_000) + "&title=x%00y%E2%80%AEz%0Aw&question=" + new string('q', 900))!; d.Is(r.Text.Length == AskAI.MaxInAddress && r.Title == "xyz w" && r.Question.Length == 500, "cut to size and cleaned", $"{r.Text.Length}, {r.Title}, {r.Question.Length}"); d.Is(AskAI.Read("arctolite-ai://ask?url=https%3A%2F%2Fexample.com%2Fa%3Fb%3D1%26c%3D2")?.Url == "https://example.com/a?b=1&c=2", "a web address");
    }
}
