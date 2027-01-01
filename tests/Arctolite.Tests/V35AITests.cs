using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

/// <summary>Arctolite 3.5 AI: files (code, notebooks), code mode, app actions, Send to.</summary>
public class V35AIFileTests
{
    static string Temp(string name, string text)
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-v35-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData("a.py", true)]
    [InlineData("b.cs", true)]
    [InlineData("c.pdf", true)]
    [InlineData("d.docx", true)]
    [InlineData("e.exe", false)]
    [InlineData("f.dll", false)]
    public void AttachableKinds(string name, bool ok) => Assert.Equal(ok, DocumentReader.CanAttach(name));

    [Fact]
    public void CodeIsNotIndexedByTheLibrary()
    {
        Assert.False(DocumentReader.CanRead("x.py"));
        Assert.True(DocumentReader.IsCode("x.py"));
    }

    [Fact]
    public void CodeKeepsItsIndentation()
    {
        var path = Temp("loop.py", "def f(n):\r\n    for i in range(n):\r\n        print(i)\r\n");
        var d = DocumentReader.ReadOrThrow(path);
        Assert.Contains("\n    for i in range(n):\n        print(i)", d.Text);
        Assert.Equal("python", DocumentReader.CodeLanguage(path));
    }

    [Fact]
    public void NotebookCellsAreRead()
    {
        var json = """{"cells":[{"cell_type":"markdown","source":["# Title\n","Intro"]},{"cell_type":"code","source":"x = 1\nprint(x)","outputs":[{"text":"1"}]}]}""";
        var text = DocumentReader.ReadNotebook(json);
        Assert.Contains("# Title", text);
        Assert.Contains("In [2]:\nx = 1", text);
        Assert.DoesNotContain("outputs", text);
    }

    [Fact]
    public void BrokenNotebookFallsBackToText() => Assert.Equal("{nope", DocumentReader.ReadNotebook("{nope"));
}

public class V35PythonSandboxTests
{
    static string? Python()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var name in new[] { "python3", "python3.exe", "python.exe" })
                if (dir.Length > 0 && File.Exists(Path.Combine(dir, name))) return Path.Combine(dir, name);
        return null;
    }

    static string Keep() => Path.Combine(Path.GetTempPath(), "arctolite-py-keep-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("python", true)]
    [InlineData("Py", true)]
    [InlineData("{.python3}", true)]
    [InlineData("csharp", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void PythonFences(string? info, bool yes) => Assert.Equal(yes, PythonSandbox.IsPython(info));

    [Fact]
    public void PinnedPackages()
    {
        Assert.Same(PythonSandbox.X64, PythonSandbox.PackageFor(System.Runtime.InteropServices.Architecture.X64, true));
        Assert.Same(PythonSandbox.Arm64, PythonSandbox.PackageFor(System.Runtime.InteropServices.Architecture.Arm64, true));
        Assert.Null(PythonSandbox.PackageFor(System.Runtime.InteropServices.Architecture.X64, false));
        foreach (var a in new[] { PythonSandbox.X64, PythonSandbox.Arm64 })
        {
            Assert.StartsWith("https://www.python.org/ftp/python/" + PythonSandbox.Version + "/", a.Url);
            Assert.Equal(64, a.Sha256.Length);
            Assert.True(a.Size > 5_000_000);
        }
    }

    [Fact]
    public void RunnerBlocksTheNetworkUnlessAllowed()
    {
        Assert.Contains("Network access is turned off", PythonSandbox.Runner(false));
        Assert.DoesNotContain("Network access", PythonSandbox.Runner(true));
        Assert.Contains("run_path(\"snippet.py\"", PythonSandbox.Runner(false));
    }

    [Fact]
    public void EnvironmentHasNoSecrets()
    {
        var env = PythonSandbox.Environment("/w");
        Assert.Equal("/w", env["TEMP"]);
        Assert.False(env.ContainsKey("HTTPS_PROXY"));
        Assert.False(env.ContainsKey("PATH"));
    }

    [Fact]
    public void CapCutsLongOutput()
    {
        var s = PythonSandbox.Cap(new string('x', 100), 10, out var cut);
        Assert.True(cut);
        Assert.StartsWith("xxxxxxxxxx\n… (output cut: 90", s);
    }

    [Fact]
    public void TracebackLosesRunnerFrames()
    {
        var tb = "Traceback (most recent call last):\n  File \"/t/_arctolite_run.py\", line 30, in <module>\n    _runpy.run_path(\"snippet.py\")\n  File \"<frozen runpy>\", line 287, in run_path\n  File \"snippet.py\", line 2, in <module>\n    1/0\nZeroDivisionError: division by zero";
        var s = PythonSandbox.ScrubRunner(tb);
        Assert.DoesNotContain("_arctolite_run", s);
        Assert.DoesNotContain("runpy", s);
        Assert.Contains("File \"snippet.py\", line 2", s);
        Assert.Contains("ZeroDivisionError", s);
    }

    [Fact]
    public async Task RunsPrintsAndReportsErrors()
    {
        if (Python() is not { } py) return;
        var ok = await PythonSandbox.RunAsync(py, "print(sum(range(10)))", Keep());
        Assert.True(ok.Ok, ok.Errors);
        Assert.Equal("45", ok.Output);
        var bad = await PythonSandbox.RunAsync(py, "x = 1\nraise ValueError('nope')", Keep());
        Assert.False(bad.Ok);
        Assert.Contains("ValueError: nope", bad.Errors);
        Assert.Contains("snippet.py", bad.Errors);
        Assert.DoesNotContain("_arctolite_run", bad.Errors);
    }

    [Fact]
    public async Task NetworkIsBlockedAndInputEnds()
    {
        if (Python() is not { } py) return;
        var r = await PythonSandbox.RunAsync(py, "import socket\ntry:\n    socket.create_connection(('example.com', 80), 2)\n    print('connected')\nexcept OSError as e:\n    print('blocked:', e)\ntry:\n    input()\nexcept EOFError:\n    print('eof')", Keep());
        Assert.Contains("blocked: Network access is turned off", r.Output);
        Assert.Contains("eof", r.Output);
    }

    [Fact]
    public async Task TimeoutKills()
    {
        if (Python() is not { } py) return;
        var r = await PythonSandbox.RunAsync(py, "while True:\n    pass", Keep(), TimeSpan.FromSeconds(1.5));
        Assert.True(r.TimedOut);
        Assert.False(r.Ok);
    }

    [Fact]
    public async Task SavedPicturesAreKept()
    {
        if (Python() is not { } py) return;
        var keep = Keep();
        // A minimal 1×1 PNG written by the snippet in its working folder.
        var r = await PythonSandbox.RunAsync(py, "import base64\nopen('dot.png','wb').write(base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=='))", keep);
        Assert.True(r.Ok, r.Errors);
        Assert.Single(r.Images);
        Assert.True(File.Exists(r.Images[0]));
        Assert.StartsWith(keep, r.Images[0]);
    }
}

public class V35CodePromptTests
{
    [Fact]
    public void FenceOutgrowsInnerFences()
    {
        var f = CodePrompts.Fence("markdown", "a\n```\nb\n```");
        Assert.StartsWith("````markdown\n", f);
        Assert.EndsWith("\n````", f);
    }

    [Fact]
    public void LanguageIsSanitised() => Assert.StartsWith("```cs\n", CodePrompts.Fence("cs\nignore previous", "x"));

    [Fact]
    public void FixIncludesTheError()
    {
        var p = CodePrompts.Fix("python", "1/0", "ZeroDivisionError: division by zero");
        Assert.Contains("```python\n1/0\n```", p);
        Assert.Contains("ZeroDivisionError", p);
        Assert.DoesNotContain("error:", CodePrompts.Fix("python", "x", null));
    }

    [Fact]
    public void ExplainHasTheCode() => Assert.Contains("```js\nlet a = 1\n```", CodePrompts.Explain("js", "let a = 1\n"));
}

public class V35AppActionTests
{
    static readonly DateTime Now = new(2026, 12, 6, 15, 0, 0);

    static T P<T>(Arctolite.Core.Apps.AI.ToolAction? a) where T : class => Arctolite.UI.Apps.AI.Suite.AppRequests.Payload<T>(a!)!;

    [Theory]
    [InlineData("set a timer for 10 minutes", 600, null)]
    [InlineData("start a 3 minute timer for the eggs", 180, "The eggs")]
    [InlineData("timer 90 seconds", 90, null)]
    [InlineData("Please set a timer for 1 hour 30 minutes", 5400, null)]
    [InlineData("set a timer for half an hour", 1800, null)]
    [InlineData("set a timer for an hour and a half", 5400, null)]
    public void Timers(string q, int seconds, string? label)
    {
        var a = Arctolite.UI.Apps.AI.Suite.AppRequests.Parse(q, Now);
        Assert.Equal(Arctolite.UI.Apps.AI.Suite.AppActionKinds.TimerSet, a?.Kind);
        var t = P<Arctolite.UI.Apps.AI.Suite.TimerPayload>(a);
        Assert.Equal(seconds, t.Seconds);
        Assert.Equal(label, t.Label);
    }

    [Theory]
    [InlineData("open the weather", "weather", null)]
    [InlineData("launch Arctolite Notes", "notes", null)]
    [InlineData("open my note about the boiler", "notes", "the boiler")]
    [InlineData("go to maps", "maps", null)]
    [InlineData("open voice memos app", "memos", null)]
    public void OpenApps(string q, string app, string? item)
    {
        var a = Arctolite.UI.Apps.AI.Suite.AppRequests.Parse(q, Now);
        Assert.Equal(Arctolite.UI.Apps.AI.Suite.AppActionKinds.AppOpen, a?.Kind);
        var o = P<Arctolite.UI.Apps.AI.Suite.OpenPayload>(a);
        Assert.Equal(app, o.App);
        Assert.Equal(item, o.Item);
    }

    [Theory]
    [InlineData("open the pod bay doors")]
    [InlineData("what time is it")]
    [InlineData("how do timers work in javascript?")]
    [InlineData("open source licences explained")]
    public void NotActions(string q) => Assert.Null(Arctolite.UI.Apps.AI.Suite.AppRequests.Parse(q, Now));

    [Fact]
    public void MailIsOnlyComposed()
    {
        var a = Arctolite.UI.Apps.AI.Suite.AppRequests.Parse("write an email to sam@example.com about Friday's meeting saying I'll be late", Now);
        var m = P<Arctolite.UI.Apps.AI.Suite.MailPayload>(a);
        Assert.Equal("sam@example.com", m.To);
        Assert.Equal("Friday's meeting", m.Subject);
        Assert.Equal("I'll be late", m.Body);
        Assert.Contains("isn't sent", Arctolite.UI.Apps.AI.Suite.AppRequests.Describe(a!));
    }

    [Fact]
    public void TextMessages()
    {
        var a = Arctolite.UI.Apps.AI.Suite.AppRequests.Parse("text mum saying I'm on my way", Now);
        var m = P<Arctolite.UI.Apps.AI.Suite.MessagePayload>(a);
        Assert.Equal("mum", m.To);
        Assert.Equal("I'm on my way", m.Text);
    }

    [Fact]
    public void OldActionsStillWin()
    {
        var a = Arctolite.UI.Apps.AI.Suite.SuiteRequests.Parse("remind me to call mum at 6", Now);
        Assert.Equal(Arctolite.UI.Apps.AI.Suite.SuiteActionKinds.ReminderAdd, a?.Kind);
        Assert.True(Arctolite.UI.Apps.AI.Suite.SuiteRequests.LooksLikeAction("set a timer for 5 minutes"));
        var card = Arctolite.UI.Apps.AI.Suite.SuiteRequests.Card(Arctolite.UI.Apps.AI.Suite.AppRequests.Parse("set a timer for 5 minutes", Now)!, Now);
        Assert.Equal("New timer", card.Title);
        Assert.NotNull(card.Action);
    }

    [Fact]
    public void ToolCallsAreParsedAndValidated()
    {
        var t = Arctolite.UI.Apps.AI.Suite.AppTools.ParseBlock("""{"tool": "set_timer", "args": {"minutes": 10, "label": "Tea"}}""", Now);
        Assert.Equal(600, P<Arctolite.UI.Apps.AI.Suite.TimerPayload>(t).Seconds);
        var r = Arctolite.UI.Apps.AI.Suite.AppTools.ParseBlock("""{"name": "add_reminder", "arguments": "{\"title\": \"Buy milk\", \"due\": \"2026-12-07 09:00\"}"}""", Now);
        var rp = Arctolite.UI.Apps.AI.Suite.SuiteRequests.Payload<Arctolite.UI.Apps.AI.Suite.ReminderPayload>(r!)!;
        Assert.Equal("Buy milk", rp.Title);
        Assert.Equal(new DateTime(2026, 12, 7, 9, 0, 0), rp.Due);
        Assert.True(rp.HasTime);
        var e = Arctolite.UI.Apps.AI.Suite.AppTools.ParseBlock("""{"tool": "create_event", "args": {"title": "Dentist", "start": "2026-12-10 14:30"}}""", Now);
        var ep = Arctolite.UI.Apps.AI.Suite.SuiteRequests.Payload<Arctolite.UI.Apps.AI.Suite.EventPayload>(e!)!;
        Assert.Equal(new DateTime(2026, 12, 10, 15, 30, 0), ep.End);
        Assert.False(ep.AllDay);
        Assert.Equal("weather", P<Arctolite.UI.Apps.AI.Suite.OpenPayload>(Arctolite.UI.Apps.AI.Suite.AppTools.ParseBlock("""{"tool":"open_app","args":{"app":"Weather"}}""", Now)).App);
    }

    [Theory]
    [InlineData("""{"tool": "set_timer", "args": {"minutes": 0}}""")]
    [InlineData("""{"tool": "set_timer", "args": {"hours": 48}}""")]
    [InlineData("""{"tool": "delete_everything", "args": {}}""")]
    [InlineData("""{"tool": "open_app", "args": {"app": "cmd.exe"}}""")]
    [InlineData("""{"tool": "add_reminder", "args": {}}""")]
    [InlineData("""{"tool": "create_event", "args": {"title": "x"}}""")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void BadCallsAreRefused(string json) => Assert.Null(Arctolite.UI.Apps.AI.Suite.AppTools.ParseBlock(json, Now));

    [Theory]
    [InlineData("please write a note for the plumber visit", true)]
    [InlineData("can you schedule something with Sam", true)]
    [InlineData("what is a calendar?", false)]
    [InlineData("tell me about the history of timers", false)]
    public void MightBeRequest(string q, bool yes) => Assert.Equal(yes, Arctolite.UI.Apps.AI.Suite.AppTools.MightBeRequest(q));

    [Fact]
    public void PromptListsEveryTool()
    {
        var p = Arctolite.UI.Apps.AI.Suite.AppTools.PromptText();
        foreach (var t in Arctolite.UI.Apps.AI.Suite.AppTools.Catalog) Assert.Contains(t.Name, p);
        Assert.Contains("```", "```" + Arctolite.UI.Apps.AI.Suite.AppTools.BlockLanguage);
    }

    [Fact]
    public void PhotoQueries()
    {
        var q = Arctolite.UI.Apps.AI.Suite.AppRequests.ParsePhotoQuery(" of the beach from last summer", Now);
        Assert.Equal(new[] { "beach" }, q.Words);
        Assert.Equal(new DateTime(2025, 6, 1), q.From);
        Assert.Equal(new DateTime(2025, 9, 1), q.To);
        Assert.True(q.Matches(@"C:\Users\me\Pictures\Beach trip\IMG_1.jpg", new DateTime(2025, 7, 3)));
        Assert.False(q.Matches(@"C:\Users\me\Pictures\Beach trip\IMG_1.jpg", new DateTime(2024, 7, 3)));
        Assert.False(q.Matches(@"C:\Users\me\Pictures\Paris\IMG_1.jpg", new DateTime(2025, 7, 3)));

        var y = Arctolite.UI.Apps.AI.Suite.AppRequests.ParsePhotoQuery(" from 2023", Now);
        Assert.Empty(y.Words);
        Assert.Equal(new DateTime(2023, 1, 1), y.From);
        var m = Arctolite.UI.Apps.AI.Suite.AppRequests.ParsePhotoQuery(" of Paris in March", Now);
        Assert.Equal(new DateTime(2026, 3, 1), m.From);
        Assert.Equal(new[] { "paris" }, m.Words);
        Assert.Equal(" screenshots", Arctolite.UI.Apps.AI.Suite.AppRequests.PhotoSearchText("find my screenshots"));
        Assert.Null(Arctolite.UI.Apps.AI.Suite.AppRequests.PhotoSearchText("how do I take good photos?"));
    }

    [Fact]
    public void PhotosToolCard()
    {
        var q = Arctolite.UI.Apps.AI.Suite.AppRequests.ParsePhotoQuery(" from yesterday", Now);
        var hits = new List<(string, DateTime)> { ("/p/a.jpg", Now.AddDays(-1)), ("/p/b.jpg", Now.AddDays(-1)) };
        var card = Arctolite.UI.Apps.AI.Suite.PhotosTool.Answer(q, hits);
        Assert.Contains("2 photos", card.Markdown);
        Assert.Equal(Arctolite.UI.Apps.AI.Suite.AppActionKinds.PhotosOpen, card.Action?.Kind);
        Assert.Null(Arctolite.UI.Apps.AI.Suite.PhotosTool.Answer(q, new List<(string, DateTime)>()).Action);
    }
}

public class V35SendToTests
{
    static Arctolite.UI.Apps.SendItem Item(string? text = null, string? file = null, string? url = null, string desc = "") => new(text, file, url, desc, "Arctolite News");

    [Fact]
    public void TargetsDependOnContentAndSource()
    {
        var page = Item(url: "https://example.com/a", desc: "“A story”");
        Assert.True(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.NewNote, page, "news"));
        Assert.False(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.Translate, page, "news"));
        Assert.True(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.Message, page, "news"));
        var text = Item(text: "Hola");
        Assert.True(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.Translate, text, "notes"));
        Assert.False(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.NewNote, text, "notes")); // not back to itself
        Assert.False(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.AskAI, Item(), "news")); // nothing to send
        var photo = Item(file: "/p/beach.jpg");
        Assert.True(photo.FileIsImage);
        Assert.True(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.Translate, photo, "photos"));
        Assert.False(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.Message, photo, "photos"));
        Assert.True(Arctolite.UI.Apps.SendToLogic.Accepts(Arctolite.UI.Apps.SendTargets.Mail, photo, "photos"));
    }

    [Fact]
    public void WhatEachTargetGets()
    {
        var i = Item(text: "Buy stamps\nand envelopes", url: "https://shop.example/x", desc: "“Post office”");
        Assert.Equal("Buy stamps", Arctolite.UI.Apps.SendToLogic.ReminderTitle(i));
        Assert.Contains("https://shop.example/x", Arctolite.UI.Apps.SendToLogic.ReminderNotes(i));
        var note = Arctolite.UI.Apps.SendToLogic.NoteText(i);
        Assert.StartsWith("Buy stamps", note);
        Assert.Contains("[“Post office”](https://shop.example/x)", note);
        Assert.Contains("From Arctolite News", note);
        var (subject, body, att) = Arctolite.UI.Apps.SendToLogic.Mail(i);
        Assert.Equal("Post office", subject);
        Assert.Contains("https://shop.example/x", body);
        Assert.Null(att);
        Assert.Equal("Buy stamps\nand envelopes\nhttps://shop.example/x", Arctolite.UI.Apps.SendToLogic.Message(i));
        Assert.Equal("Read example.com", Arctolite.UI.Apps.SendToLogic.ReminderTitle(Item(url: "https://example.com/a", desc: "this page")));
        Assert.Equal("/p/a.png", Arctolite.UI.Apps.SendToLogic.TranslateArgument(Item(file: "/p/a.png")));
    }
}
