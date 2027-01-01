using Arctolite.Core.Apps.AI;
using Xunit;

namespace Arctolite.Tests;

/// <summary>
/// 3.16.1 report: the intro downloaded Gemma 3 1B, then the AI island offered "Download Gemma 3 1B" again (it only knew
/// "not installed": llama.cpp was missing), and starting llama-server showed Windows' 0xc0000022 box. These cover the
/// shared "what's missing" logic, adopting a downloaded model, and the runtime repair / error-mode decisions.
/// </summary>
public class AISetupTests
{
    static AIModelInfo Gemma => ModelCatalog.Find(ModelCatalog.DefaultKey)!;

    [Fact]
    public void ModelOnDiskButNoRuntimeOffersOnlyTheEngine()
    {
        var n = AISetupNeeds.For(Gemma.Name, Gemma.File.Size, modelPresent: true, runtimeInstalled: false, runtimeBytes: 25_611_608);
        Assert.True(n.OnlyRuntime);
        Assert.False(n.ModelMissing);
        Assert.Equal(25_611_608, n.MissingBytes);
        Assert.Equal("llama.cpp", n.DownloadName);
        Assert.DoesNotContain("Download Gemma", n.Title(b => $"{b / 1_000_000} MB"));
        Assert.Contains("llama.cpp", n.Title(b => $"{b / 1_000_000} MB"));
        Assert.Contains("already downloaded", n.Explanation);
    }

    [Fact]
    public void NothingOnDiskOffersTheModelWithItsFullSize()
    {
        var n = AISetupNeeds.For(Gemma.Name, Gemma.File.Size, false, false, 100);
        Assert.Equal(Gemma.File.Size + 100, n.MissingBytes);
        Assert.Equal("Gemma 3 1B", n.DownloadName);
        Assert.StartsWith("Download Gemma 3 1B", n.Title(_ => "x"));
        Assert.False(n.Ready);
    }

    [Fact]
    public void EverythingThereIsReady()
    {
        var n = AISetupNeeds.For(Gemma.Name, Gemma.File.Size, true, true, 100);
        Assert.True(n.Ready);
        Assert.Equal(0, n.MissingBytes);
    }

    [Fact]
    public void AdoptsADownloadedModelInsteadOfOfferingAnother()
    {
        var keys = ModelCatalog.All.Select(m => m.Key).ToList();
        // Settings say 4B (picked while the AI window was open) but only 1B is on disk: use 1B.
        Assert.Equal("gemma3-1b", AISetup.AdoptInstalledModel("gemma3-4b", false, keys, k => k == "gemma3-1b"));
        // The settings' model is there: keep it.
        Assert.Null(AISetup.AdoptInstalledModel("gemma3-4b", false, keys, k => k is "gemma3-4b" or "gemma3-1b"));
        // Nothing downloaded: keep the settings (the download is offered).
        Assert.Null(AISetup.AdoptInstalledModel("gemma3-4b", false, keys, _ => false));
        // A custom .gguf that exists always wins.
        Assert.Null(AISetup.AdoptInstalledModel("gemma3-4b", true, keys, k => k == "gemma3-1b"));
        // Some other catalog model is the only one: use it.
        var other = keys.First(k => k != "gemma3-1b" && k != "gemma3-4b");
        Assert.Equal(other, AISetup.AdoptInstalledModel("gemma3-4b", false, keys, k => k == other));
        // An unknown saved key means the default; when that's on disk it's adopted (fixing the key).
        Assert.Equal("gemma3-1b", AISetup.AdoptInstalledModel("no-such-model", false, keys, k => k == "gemma3-1b"));
    }

    [Fact]
    public async Task EngineSeesTheIntrosModelAndAsksOnlyForTheRuntime()
    {
        var dir = Directory.CreateTempSubdirectory("ai-setup").FullName;
        try
        {
            await using var engine = new AIEngine(dir, new AISettings(), new HttpClient(new FakeHandler()), Array.Empty<ISearchProvider>());
            // What the 3.16.1 intro left: just the model (sparse file of the pinned size), no llama.cpp.
            var model = AIEngine.ModelFile(dir, Gemma);
            Directory.CreateDirectory(Path.GetDirectoryName(model)!);
            using (var fs = File.Create(model)) fs.SetLength(Gemma.File.Size);
            Assert.True(engine.IsModelInstalled(Gemma.Key));
            Assert.False(engine.IsInstalled);
            var needs = engine.SetupNeeds();
            Assert.True(needs.OnlyRuntime);
            Assert.Equal(AIDownloads.RuntimeFor(false)?.Size ?? 0, needs.MissingBytes);

            // With llama.cpp unpacked too, nothing is missing.
            if (AIDownloads.RuntimeFor(false) is { } rt)
            {
                var rd = AIDownloads.RuntimeDir(dir, rt);
                Directory.CreateDirectory(rd);
                File.WriteAllText(Path.Combine(rd, ".complete"), AIDownloads.LlamaBuild);
                File.WriteAllText(AIDownloads.ServerExe(rd), "");
                Assert.True(engine.RuntimeReady);
                Assert.True(engine.IsInstalled);
                Assert.True(engine.SetupNeeds().Ready);
            }

            // A half-finished download (.part only) isn't "downloaded".
            File.Move(model, model + ".part");
            Assert.False(engine.IsModelInstalled(Gemma.Key));
            Assert.True(engine.SetupNeeds().ModelMissing);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ProbeRefusalsDecideTheRepair()
    {
        Assert.Null(RuntimeProbe.Decide(Array.Empty<RuntimeProbe.Refusal>()));
        Assert.Equal(LlamaStartProblem.AccessDenied, RuntimeProbe.Decide(new[] { new RuntimeProbe.Refusal("ggml-base.dll", 5) }));
        Assert.Equal(LlamaStartProblem.FileLocked, RuntimeProbe.Decide(new[] { new RuntimeProbe.Refusal("llama.dll", 32), new RuntimeProbe.Refusal("x.dll", 5) }));
        Assert.Equal(LlamaStartProblem.DllMissing, RuntimeProbe.Decide(new[] { new RuntimeProbe.Refusal("llama-server.exe", 2), new RuntimeProbe.Refusal("x.dll", 5) }));
        Assert.Equal(LlamaStartProblem.Quarantined, RuntimeProbe.Decide(new[] { new RuntimeProbe.Refusal("mtmd.dll", 225) }));
        Assert.Equal(LlamaStartProblem.BlockedByPolicy, RuntimeProbe.Decide(new[] { new RuntimeProbe.Refusal("mtmd.dll", 4551) }));

        // Unpack again (as us) once for what a fresh unpack fixes; never loop, never for policy/quarantine.
        Assert.True(RuntimeProbe.ShouldRepair(LlamaStartProblem.AccessDenied, alreadyRepaired: false));
        Assert.True(RuntimeProbe.ShouldRepair(LlamaStartProblem.DllMissing, false));
        Assert.False(RuntimeProbe.ShouldRepair(LlamaStartProblem.AccessDenied, alreadyRepaired: true));
        Assert.False(RuntimeProbe.ShouldRepair(LlamaStartProblem.BlockedByPolicy, false));
        Assert.False(RuntimeProbe.ShouldRepair(LlamaStartProblem.Quarantined, false));
        Assert.False(RuntimeProbe.ShouldRepair(null, false));
    }

    [Fact]
    public void ProbeIsHarmlessOffWindows()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.Empty(RuntimeProbe.Probe(Path.GetTempPath()));
    }

    [Fact]
    public void StartupFilesMatchWhatTheArchiveKeeps()
    {
        foreach (var f in RuntimeProbe.StartupFiles) Assert.True(AIDownloads.Needed(f), f);
    }

    [Fact]
    public void MissingVcRuntimeIsNamed()
    {
        var missing = RuntimeProbe.MissingVcRuntime(@"C:\Windows\System32", p => !p.EndsWith("vcruntime140_1.dll", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new[] { "vcruntime140_1.dll" }, missing);
        Assert.Empty(RuntimeProbe.MissingVcRuntime(null, _ => false));
        Assert.Equal(LlamaStartProblem.VcRuntimeMissing, LlamaStartup.Refine(LlamaStartProblem.DllMissing, missing));
        Assert.Equal(LlamaStartProblem.AccessDenied, LlamaStartup.Refine(LlamaStartProblem.AccessDenied, missing));
        Assert.Equal(LlamaStartProblem.DllMissing, LlamaStartup.Refine(LlamaStartProblem.DllMissing, Array.Empty<string>()));
        Assert.False(LlamaStartup.CanRepair(LlamaStartProblem.VcRuntimeMissing));
        Assert.True(LlamaStartup.IsBlocked(LlamaStartProblem.VcRuntimeMissing));
        Assert.Contains("aka.ms/vs/17/release/vc_redist", LlamaStartup.Explain(LlamaStartProblem.VcRuntimeMissing, unchecked((int)0xC0000135), null));
    }

    [Fact]
    public void QuietStartAddsTheNoDialogFlags()
    {
        Assert.Equal(0x8003u, QuietStart.ModeFor(0));
        Assert.Equal(0x8003u | 0x4u, QuietStart.ModeFor(0x4));
        Assert.Equal(42, QuietStart.Run(() => 42));
    }

    [Fact]
    public void WrongMachineFindsAForeignDll()
    {
        var machines = new Dictionary<string, ushort?> { ["a.exe"] = 0xAA64, ["b.dll"] = 0x8664, ["c.dll"] = null };
        Assert.Equal(("b.dll", (ushort)0x8664), AIDownloads.WrongMachine(machines.Keys, 0xAA64, f => machines[f]));
        Assert.Null(AIDownloads.WrongMachine(new[] { "a.exe", "c.dll" }, 0xAA64, f => machines[f]));
    }
}
