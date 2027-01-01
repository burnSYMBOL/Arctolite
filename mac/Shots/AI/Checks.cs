using Arctolite.Checks;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.AI;

// ./check.sh ai: every screen with a pretend engine (Fake.cs).  REAL=1 ./check.sh ai: conversations with the real model (Real.cs).
if (Environment.GetEnvironmentVariable("REAL") is { Length: > 0 }) { SpeechIO.System = new FakeSpeech(); QuickKeys.StandIn = (_, _) => true; return Real.Run(args); }
Answers.Fill();
// Three parts at the same time: the chat, everything around it (it starts with what the first leaves behind, made anew), and speech with the quick-ask bar and questions from other apps.
if (args.Length < 2)
{
    var main = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "arctolite-shots", "ai")); var me = Environment.ProcessPath!; var dll = Environment.GetCommandLineArgs()[0];
    var runs = new[] { "chat", "rest", "voice" }.Select(async p => { var i = new System.Diagnostics.ProcessStartInfo(me) { RedirectStandardOutput = true, UseShellExecute = false }; if (Path.GetFileNameWithoutExtension(me) == "dotnet") i.ArgumentList.Add(dll); i.ArgumentList.Add(Path.Combine(main, p)); i.ArgumentList.Add(p); using var r = System.Diagnostics.Process.Start(i)!; Console.Write(await r.StandardOutput.ReadToEndAsync()); await r.WaitForExitAsync(); return r.ExitCode; }).ToArray();
    Task.WaitAll(runs); return runs.Any(r => r.Result != 0) ? 1 : 0;
}
bool rest = args[1] == "rest", voice = args[1] == "voice"; var speech = new FakeSpeech(); SpeechIO.System = speech; QuickKeys.StandIn = VoiceChecks.Keyboard;
return Drive.Run("ai", args, Arctolite.Program.Window, async d =>
{
    AIWindow W() => (AIWindow)d.W; TextBox Box() => d.All<TextBox>(b => b.AcceptsReturn).Last();
    async Task Ask(string q, bool wait = true) { Box().Focus(); await d.Type(q); await d.Key(Key.Enter); if (wait) await d.Until(() => d.Sees(" s ·") || d.Named("Copy") is not null && !d.Sees("Thinking…"), 9000); await d.Pump(150); }
    async Task Look(string name) { await d.Pic(name + "-dark"); W().SetLook(AppLook.Light); await d.Pump(200); await d.Pic(name + "-light"); W().SetLook(AppLook.Dark); await d.Pump(120); }
    Task Restart() => d.Reopen(AIApp.Forget);
    W().SetLook(AppLook.Dark);
    if (voice) { await VoiceChecks.Run(d, speech); return; }
    if (rest)
    {
        foreach (var q in new[] { "What is new about heat pumps?", "Show me code", "Everything", "How does a heat pump work?" }) { await d.Key(Key.N, RawInputModifiers.Meta); await Ask(q); await d.Until(() => d.Sees("Related"), 15000); }
        await Around(); return;
    }

    // First run, without the model
    d.Is(d.Sees("Set up Arctolite AI"), "asks before downloading the model"); d.Is(d.Sees("4.8 GB"), "says how big it is"); d.Is(d.Sees("Apache 2.0"), "and its licence"); await Look("01-setup");
    { // The app was moved or its disk image ejected while it was open.
        await d.Click("Not now"); await d.Pump(300); var there = Arctolite.Core.Apps.AI.AIHost.BundledRuntime; Arctolite.Core.Apps.AI.AIHost.BundledRuntime = Path.Combine(Path.GetTempPath(), "gone", "llama");
        try { _ = ((Arctolite.UI.Apps.AI.AIWindow)d.W).SetupForChecks(); await d.Pump(400); d.Is(d.Sees("Open Arctolite AI again") && !d.Sees("4.8 GB"), "a moved app says so and offers no download"); await d.Pic("01b-moved"); await d.Click("Cancel"); await d.Pump(300); } finally { Arctolite.Core.Apps.AI.AIHost.BundledRuntime = there; }
        _ = ((Arctolite.UI.Apps.AI.AIWindow)d.W).SetupForChecks(); await d.Pump(400);
    }
    await d.Click("Download (4.8 GB)"); await d.Pump(300); await d.Pic("02-downloading", 0); d.Is(d.Sees("Downloading Gemma 4 E4B"), "shows the download"); await d.Until(() => !d.Sees("Set up Arctolite AI"), 5000); d.Is(d.Sees("What do you want to know?"), "then it's ready");
    await Look("03-empty");

    // A plain answer
    await Ask("How does a heat pump work?", wait: false); await d.Until(() => d.Sees("moves heat"), 4000); d.Is(d.Named("Stop") is not null, "the send button stops while it writes"); await d.Pic("04-streaming", 0);
    await d.Until(() => d.Sees("How long does one last?"), 9000); d.Is(FakeEngine.LastOptions is { WebSearch: false, OfflineToolsOnly: true }, "with the web off nothing goes online"); d.Is(d.Sees("from memory"), "says it's from memory"); d.Is(d.Sees("Today"), "it's in the history"); await Look("05-answer");
    await d.Click("Copy"); d.Is(d.Toast == "Copied", "copy"); await d.Click("Ask: How long does one last?"); await d.Until(() => d.Sees("You asked: How long does one last?"), 4000); d.Is(FakeEngine.LastQuestion == "How long does one last?", "a follow-up is asked");

    // Regenerate, versions, stop, continue
    await d.Click("Regenerate"); await d.Until(() => d.Sees("2/2"), 4000); d.Is(d.Sees("2/2"), "the answer before is kept"); await d.Click("Previous version"); d.Is(d.Sees("1/2"), "and can be looked at");
    FakeEngine.Delay = 40; await Ask("Tell me a long story", wait: false); await d.Until(() => d.Sees("lighthouse"), 5000); await d.Click("Stop"); await d.Pump(300); d.Is(d.Named("Continue the answer") is not null, "a stopped answer can go on"); await d.Pic("06-stopped"); FakeEngine.Delay = 3; await d.Click("Continue the answer"); await d.Until(() => d.Sees("the end of it."), 4000); d.Is(d.Sees("the end of it."), "continue");
    // Edit
    await d.Key(Key.Up); d.Is(Box().Text == "Tell me a long story", "↑ brings the last question back"); Box().Text = "";

    // The web: sources, citations, tools, pictures
    await d.Click("Web search (⇧⌘S)"); d.Is(d.Toast!.StartsWith("Web search on"), "the globe turns the web on"); await d.Key(Key.N, RawInputModifiers.Meta); d.Is(d.Sees("What do you want to know?"), "⌘N: a new chat");
    d.Is(d.Named("Web search (⇧⌘S)") is not null, "a new chat has the web off again"); await d.Click("Web search (⇧⌘S)"); d.Is(d.Named("Search focus: Web") is not null, "focus and time appear"); await d.Click("Search focus: Web"); await d.Pic("07-focus"); await d.Click("News"); await d.Pump(100);
    await Ask("What is new about heat pumps?"); await d.Until(() => d.Sees("Related"), 5000); d.Is(FakeEngine.LastOptions is { WebSearch: true, Focus: SearchFocus.News }, "asked with news"); d.Is(d.Sees("Sources · 3"), "sources"); d.Is(d.All<CitationChip>().Count() >= 3, "citations are chips"); await Look("08-web");
    // Weather with the web off
    await d.Key(Key.N, RawInputModifiers.Meta); await Ask("What's the weather in Paris tomorrow?"); await d.Pump(300); d.Is(d.Sees("Weather needs the internet"), "says when the web would be needed"); await d.Pic("09-needs-web"); await d.Click("Ask with the web"); await d.Until(() => FakeEngine.LastOptions!.WebSearch, 3000); d.Is(FakeEngine.LastOptions is { WebSearch: true, Regenerate: true }, "one click asks with it"); await d.Pump(400);
    await d.Key(Key.N, RawInputModifiers.Meta); await Ask("Weather card"); await d.Pump(500); await Look("10-tool");

    // Thinking, code, tables, maths, long
    await Ask("Which is bigger?"); await d.Until(() => d.Sees("Thought for") || d.Sees("Thoughts"), 4000); d.Is(!d.Sees("compare the two"), "thinking is folded"); await d.Click(d.All<GlassButton>(b => b.Text?.StartsWith("Thought") == true).Last()); d.Is(d.Sees("compare the two"), "and opens"); await d.Pic("11-thinking");
    await d.Key(Key.N, RawInputModifiers.Meta); await Ask("Show me code"); await d.Until(() => d.Sees("Related"), 9000); d.Is(d.Named("Run this Python code (asks first)") is not null, "Python can be run"); await Look("12-code");
    await d.Key(Key.N, RawInputModifiers.Meta); await Ask("Everything"); await d.Until(() => d.Sees("Related"), 15000); await d.Pic("13-everything-end"); foreach (var sv in d.All<ScrollViewer>(s => s.Extent.Height > s.Viewport.Height + 300)) sv.Offset = default; await d.Pump(200); await d.Pic("14-everything-top"); d.Is(d.Named("Jump to the latest") is not null, "a button leads back down"); await d.Click("Jump to the latest"); await d.Pump(400);

    // Python, really run, inside the sandbox
    await d.Key(Key.N, RawInputModifiers.Meta); if (PythonSandbox.MacPython() is not null)
    {
        await Ask("Sandbox"); await d.Until(() => d.Named("Run this Python code (asks first)") is not null, 6000); await d.Pump(200); await d.Click("Run this Python code (asks first)"); await d.Pic("15-run-asks"); await d.Click("Run"); await d.Until(() => d.Sees("Python output"), 15000); var o = string.Join("\n", d.All<SelectableTextBlock>().Select(t => t.Text)); d.Is(o.Contains("sum 45"), "Python runs", o.Length > 300 ? o[^300..] : o); d.Is(o.Contains("net blocked") && o.Contains("home blocked") && o.Contains("write blocked"), "with no network, no reading of the user's files, no writing elsewhere"); await d.Pic("16-python"); await d.Click("Done");
    }

    // Documents and pictures
    var doc = Path.Combine(d.Dir, "Lease agreement.md"); File.WriteAllText(doc, "# Lease\nThe rent is £1,140 per month."); W().OpenFiles([doc, Path.Combine(d.Dir, "03-empty-dark.png")]); await d.Until(() => d.Sees("can't see pictures yet"), 5000); d.Is(d.Sees("can't see pictures yet"), "is honest about pictures"); await Look("17-attached");
    await Ask("How much is the rent?"); await d.Until(() => FakeEngine.LastOptions?.Documents?.Count == 2, 9000); await d.Pump(500); d.Is(FakeEngine.LastOptions?.Documents?.Any(x => x.Text.Contains("1,140")) == true, "the document goes with the question"); d.Is(FakeEngine.LastOptions?.Documents?.Any(x => x.Text.Contains("What do you want to know")) == true, "and the text macOS reads in the picture"); await d.Pic("18-documents");
    await Ask("And when is it due?"); d.Is(FakeEngine.LastOptions!.EarlierDocuments is [{ Title: "Lease agreement" }, { Title: "Text in 03-empty-dark.png" }], "the document and the picture stay part of the chat", string.Join(", ", FakeEngine.LastOptions.EarlierDocuments?.Select(x => x.Title) ?? [])); await d.Click("Remove Lease agreement.md"); await Ask("Anything else?"); d.Is(FakeEngine.LastOptions!.EarlierDocuments is [{ Title: "Text in 03-empty-dark.png" }], "the document until it's taken off");

    // Composer: slash, presets, lengths, thinking
    await d.Key(Key.N, RawInputModifiers.Meta); Box().Focus(); await d.Type("/we"); await d.Pump(200); d.Is(d.Sees("/weather"), "slash lists tools"); await d.Pic("19-slash"); await d.Key(Key.Enter); d.Is(d.Sees("Weather: e.g."), "picking one shows an example"); await d.Type("Rome"); await d.Key(Key.Enter); await d.Pump(400); d.Is(FakeEngine.LastOptions!.ForcedTool == "weather" && FakeEngine.LastQuestion == "Rome", "and is used"); 
    await d.Click("Think first"); await Ask("Hm?"); d.Is(FakeEngine.LastOptions!.Thinking == true, "thinking for one chat"); await d.Click("Answer length: Normal"); await d.Click("Detailed"); await Ask("More?"); d.Is(FakeEngine.LastOptions!.Length == AnswerLength.Detailed, "length");
    Box().Focus(); await d.Type("two"); await d.Key(Key.Enter, RawInputModifiers.Shift); await d.Type("lines"); d.Is(Box().Text == "two\nlines", "⇧Return: a new line"); await d.Click("Presets ▾"); await d.Pic("20-presets"); await d.Click("Key points"); await d.Pump(400); d.Is(FakeEngine.LastQuestion.StartsWith("List the key points") && FakeEngine.LastQuestion.EndsWith("two\nlines"), "a preset");

    // Private chat
    int before = AIApp.Engine.Store.Conversations().Count; await d.Key(Key.N, RawInputModifiers.Meta | RawInputModifiers.Shift); await Ask("A secret"); await Ask("Another"); d.Is(FakeEngine.LastOptions is { Incognito: true, History.Count: 2 }, "private: the chat is sent from memory"); d.Is(AIApp.Engine.Store.Conversations().Count == before, "and not saved"); await d.Pic("21-private");
    await d.Key(Key.N, RawInputModifiers.Meta);


    async Task Around()
    {
    // History: search, pin, folder, tags, delete and undo, a restart
    await d.Key(Key.N, RawInputModifiers.Meta); await d.Key(Key.F, RawInputModifiers.Meta); await d.Type("Fibonacci"); await d.Until(() => d.Sees("1 chat"), 3000); d.Is(d.Sees("1 chat"), "search finds words inside chats"); await d.Pic("22-search"); d.All<TextBox>(b => !b.AcceptsReturn).First().Text = ""; await d.Pump(400); await d.Until(() => d.Sees("Today"), 3000);
    async Task Row(string item) { await d.Click(d.All<TextBlock>(t => t.Text == "How does a heat pump work?" && t.TranslatePoint(default, d.W)!.Value is { X: < 280, Y: > 60 }).First(), MouseButton.Right); if (item == "Rename") await d.Pic("23-row-menu"); await d.Click(item); await d.Pump(200); }
    await Row("Pin"); await d.Until(() => d.Sees("Pinned"), 2000); d.Is(d.Sees("Pinned"), "pin"); await Row("Move to folder…"); await d.Click("New folder…"); await d.Pump(250); await d.Type("House"); await d.Key(Key.Enter); await d.Until(() => d.Named("Folder House") is not null, 3000); d.Is(d.Named("Folder House") is not null, "folders");
    await Row("Tags…"); await d.Pump(200); await d.Type("heating, ideas"); await d.Key(Key.Enter); await d.Until(() => d.Sees("#heating"), 3000); d.Is(d.Named("Tag heating") is not null, "tags"); await d.Click("Folder House"); await d.Pic("24-folders"); await d.Click("All chats");
    await Row("Delete"); d.Is(d.Toast == "Chat deleted", "delete"); await d.Click("Undo"); await d.Pump(200); d.Is(d.Sees("How does a heat pump work?"), "undo"); await Row("Rename"); await d.Pump(200); await d.Type("Heat pumps"); await d.Key(Key.Enter); await d.Until(() => d.Sees("Heat pumps"), 3000);
    await Restart(); await d.Until(() => d.Sees("Heat pumps"), 4000); d.Is(d.Sees("Heat pumps") && d.Sees("House"), "chats, names and folders survive a restart"); await d.Click(d.All<TextBlock>(t => t.Text == "Heat pumps").First()); await d.Until(() => d.Sees("moves heat"), 4000); d.Is(d.Sees("moves heat"), "an old chat opens");

    // Export
    var md = Path.Combine(d.Dir, "chat.md"); Pick.Answer = _ => md; await d.Key(Key.E, RawInputModifiers.Meta); await d.Pump(300); await d.Pic("25-export"); await d.Click("Markdown file…"); await d.Until(() => File.Exists(md), 3000); d.Is(File.ReadAllText(md).Contains("moves heat"), "Markdown export");
    await d.Click(d.All<TextBlock>(t => t.Text == "Everything").First()); await d.Pump(500); var pdf = Path.Combine(d.Dir, "chat.pdf"); Pick.Answer = _ => pdf; await d.Key(Key.E, RawInputModifiers.Meta); await d.Pump(300); await d.Click("PDF…"); await d.Until(() => File.Exists(pdf), 8000); d.Is(File.Exists(pdf) && new FileInfo(pdf).Length > 5000, "PDF export"); Pick.Answer = null;

    // Settings, each page
    foreach (var (key, name, see) in new[] { ("models", "26-models", "Gemma 4 E4B"), ("performance", "27-performance", "16K"), ("answers", "28-answers", "Prompt presets"), ("search", "29-search", "Search providers"), ("offline", "30-offline", "Places"), ("tools", "31-tools", "Calculator"), ("library", "32-library", "No folders yet"), ("privacy", "33-privacy", "Network log"), ("look", "34-look", "created by burnSYMBOL.com") })
    { _ = W().ShowSettings(key); await d.Pump(350); d.Is(d.Sees(see) || key == "privacy" && d.Sees("What goes online"), "settings: " + key); if (key is "models" or "look") await Look(name); else await d.Pic(name); if (key == "performance") { d.All<GlassButton>(b => b.Text == "Test speed").First().Raise(); await d.Pump(200); d.Is(d.Sees("41.3"), "speed test"); } if (key == "models") { await d.Click("Show all models (56)"); await d.Pump(300); d.Is(d.Sees("Recommended for this Mac"), "all models"); await d.Pic("35-all-models"); } await d.Click("Done"); await d.Pump(200); }
    _ = W().ShowPrivacy(); await d.Pump(300); await d.Click("Show network log"); await d.Pump(300); d.Is(d.Sees("en.wikipedia.org"), "the network log"); await d.Pic("36-network-log"); await d.Key(Key.Escape); await d.Key(Key.Escape); await d.Pump(200);
    _ = W().ShowSettings("answers"); await d.Pump(300); await d.Click("Detailed"); await d.Click("Done"); await d.Pump(300); d.Is(AIApp.Settings.Length == AnswerLength.Detailed && AIApp.Engine.Settings.Length == AnswerLength.Detailed, "a changed setting is kept and used");
    await d.Key(Key.OemQuestion, RawInputModifiers.Meta | RawInputModifiers.Shift); await d.Pic("37-shortcuts"); await d.Click("Done");
    await d.Click("Model: Gemma 4 E4B, thinking on. Switch model".Replace(", thinking on", "")); await d.Pic("38-model-menu"); await d.Key(Key.Escape);

    // Lock
    MacLock.Answer = null; d.Is(MacLock.Available() || true, "macOS says whether it can unlock: " + MacLock.Available()); MacLock.Answer = _ => true; AIApp.Prefs.LockEnabled = true; AIApp.SavePrefs(); MacLock.Answer = _ => false; await Restart(); d.Is(d.Sees("Arctolite AI is locked"), "locked when it opens"); await d.Pic("39-locked"); await d.Click("Unlock"); d.Is(d.Sees("Arctolite AI is locked"), "stays locked without Touch ID"); MacLock.Answer = _ => true; await d.Click("Unlock"); await d.Pump(300); d.Is(!d.Sees("Arctolite AI is locked"), "unlocks"); AIApp.Prefs.LockEnabled = false;

    // A small window
    d.W.Width = 700; d.W.Height = 520; await d.Pump(300); await Look("40-small-empty"); await d.Key(Key.F, RawInputModifiers.Meta); await d.Pic("41-small-drawer"); await d.Click(d.All<TextBlock>(t => t.Text == "Show me code").First()); await d.Pump(500); d.Is(d.Sees("Here is a function"), "a chat opens from the drawer"); await Look("42-small-chat"); _ = W().ShowSettings(null); await d.Pump(300); await d.Pic("43-small-settings"); await d.Click("Done"); d.W.Width = 480; await d.Pump(300); await d.Pic("44-narrow");
    }
}, d => { FakeEngine.Installed = rest || voice; MacEngine.Create = (dir, s) => new FakeEngine(dir, s); });

static class Answers
{
    static AIEvent T(string s) => new AIToken(s);
    public static void Fill()
    {
        var s = FakeEngine.Script;
        s["How does a heat pump work?"] = () => [new AIStep("think", "Thinking…"), T("A heat pump **moves heat** instead of making it, much like a fridge turned around.\n\n1. A cold liquid outside soaks up heat from the air, even in winter.\n2. A compressor squeezes it, which makes it hot.\n3. Indoors it gives that heat to your rooms, and starts again.\n\nBecause it only moves heat, it delivers about *three times* the energy it uses. See [how it works](https://en.wikipedia.org/wiki/Heat_pump) for a drawing.")];
        s["Tell me a long story"] = () => [T("Once upon a time there was a lighthouse on a black rock, and in it lived a keeper who had never seen the city. " + string.Concat(Enumerable.Repeat("Every night the light went round and round. ", 30)))];
        s["What is new about heat pumps?"] = () => [new AIStep("search", "DuckDuckGo"), new AISourcesFound([new(1, "Heat pump sales pass gas boilers for the first time", "https://www.reuters.com/a", "reuters.com", "Sales rose by a fifth."), new(2, "New refrigerants explained: what propane means for your home and why it matters", "https://www.theverge.com/b", "theverge.com", "Propane is taking over."), new(3, "Heat pump", "https://en.wikipedia.org/wiki/Heat_pump", "en.wikipedia.org", "A heat pump is a device.")]), new AIStep("read", "Reading 3 pages…"), T("Heat pumps outsold gas boilers for the first time this year [1]. Newer ones use propane, which harms the climate far less [2][3].\n\n- They work down to −25 °C [2]\n- Prices fell by about 10 % [1]\n\nInstallers are still hard to find in many places. That is only slowly getting better, according to nobody in particular.")];
        s["Weather card"] = () => [new AIToolResult(new ToolOutput("weather", "Weather in Rome", "x", "**Rome, Lazio, Italy**\n\n| Day | | High / Low | Rain | Wind |\n|---|---|---|---|---|\n| Tomorrow | ⛅ partly cloudy | 15° / 8° | 30% | 8 km/h |\n\nComputed on this PC.", "https://open-meteo.com/")), new AISourcesFound([new(1, "Weather in Rome", "tool:weather", "weather", null)]), T("Rome will be partly cloudy tomorrow, 15 °C at most [1].")];
        s["Which is bigger?"] = () => [new AIThinking("Let me compare the two numbers. "), new AIThinking("9.9 is 9.90, and 9.11 is smaller."), T("**9.9** is bigger than 9.11.")];
        s["Show me code"] = () => [T("Here is a function:\n\n```python\ndef fib(n):\n    \"\"\"The n-th Fibonacci number.\"\"\"\n    a, b = 0, 1\n    for _ in range(n):\n        a, b = b, a + b\n    return a\n\nprint([fib(i) for i in range(12)])  # a long comment that goes on and on past the edge of the window so that it has to scroll sideways\n```\n\nIt uses `a` and `b` and no recursion, so it stays fast for a big `n`. Call it with any whole number that isn't negative and it gives you the number at that place in the sequence.")];
        s["Sandbox"] = () => [T("```python\nimport socket, os, glob\nprint('sum', sum(range(10)))\ntry:\n    import urllib.request; urllib.request.urlopen('http://93.184.215.14', timeout=3); print('net open')\nexcept Exception: print('net blocked')\ntry: print('home open', len(os.listdir('/Users/' + os.listdir('/Users')[0])))\nexcept Exception: print('home blocked')\ntry: open('/private/tmp/arctolite-check.txt', 'w'); print('write open')\nexcept Exception: print('write blocked')\n```")];
        s["Everything"] = () => [T("# A long answer\n\nSome **bold**, *italic*, ~~struck~~ and `code`, and $5 or $10 stay money while $x^2 + y^2 = r^2$ is maths.\n\n## A table\n\n| Planet | Diameter (km) | Moons | What it's known for |\n|---|---:|---:|---|\n| Jupiter | 142,984 | 95 | The Great Red Spot, a storm bigger than the Earth that has raged for centuries |\n| Saturn | 120,536 | 146 | Rings of ice |\n| Uranus | 51,118 | 28 | Lying on its side |\n\n## A list\n\n- One\n  - Nested\n    - Deeper\n- Two\n\n1. First\n2. Second\n\n- [x] Done\n- [ ] Not done\n\n> A quotation, set apart from the rest.\n\n$$\\frac{a}{b} = \\sqrt{c}$$\n\n---\n\n" + string.Concat(Enumerable.Range(1, 14).Select(i => $"### Part {i}\n\nThis is paragraph {i} of a long answer. It has several sentences so that it wraps onto more than one line in a window of an ordinary width, and so that scrolling has something to do. See https://example.com/a/rather/long/address/that/is/shortened/{i}.\n\n")))];
    }
}
