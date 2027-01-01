using Arctolite.Core.Apps.AI;
using Xunit;

namespace Arctolite.Tests;

/// <summary>llama-server start failures: exit-code mapping, retry/repair policy, friendly text, process ledger, runtime checks.</summary>
public class LlamaStartupTests
{
    [Fact]
    public void UserReportedExitCodeIsAccessDenied()
    {
        Assert.Equal(LlamaStartup.StatusAccessDenied, -1073741790);
        Assert.Equal(LlamaStartProblem.AccessDenied, LlamaStartup.Classify(-1073741790, ""));
        Assert.Equal("0xC0000022", LlamaStartup.Hex(-1073741790));
    }

    [Theory]
    [InlineData(unchecked((int)0xC0000135), LlamaStartProblem.DllMissing)]
    [InlineData(unchecked((int)0xC0000139), LlamaStartProblem.DllMissing)]
    [InlineData(unchecked((int)0xC0000142), LlamaStartProblem.DllInitFailed)]
    [InlineData(unchecked((int)0xC000007B), LlamaStartProblem.BadImage)]
    [InlineData(unchecked((int)0xC000001D), LlamaStartProblem.UnsupportedProcessor)]
    [InlineData(unchecked((int)0xC0000043), LlamaStartProblem.FileLocked)]
    [InlineData(unchecked((int)0xC0000428), LlamaStartProblem.BlockedByPolicy)]
    [InlineData(unchecked((int)0xC0000906), LlamaStartProblem.Quarantined)]
    [InlineData(unchecked((int)0xC0000005), LlamaStartProblem.Crashed)]
    [InlineData(1, LlamaStartProblem.Other)]
    public void ExitCodesMap(int code, LlamaStartProblem expected) => Assert.Equal(expected, LlamaStartup.Classify(code, "some log"));

    [Fact]
    public void LogRefinesOrdinaryExits()
    {
        Assert.Equal(LlamaStartProblem.OutOfMemory, LlamaStartup.Classify(1, "ggml_backend_cpu_buffer_type_alloc_buffer: failed to allocate buffer"));
        Assert.Equal(LlamaStartProblem.ModelLoadFailed, LlamaStartup.Classify(1, "llama_model_load: error loading model: invalid magic"));
        Assert.Equal(LlamaStartProblem.OutOfMemory, LlamaStartup.Classify(unchecked((int)0xC0000005), "out of memory"));
    }

    [Theory]
    [InlineData(5, LlamaStartProblem.AccessDenied)]
    [InlineData(32, LlamaStartProblem.FileLocked)]
    [InlineData(225, LlamaStartProblem.Quarantined)]
    [InlineData(4551, LlamaStartProblem.BlockedByPolicy)]
    [InlineData(193, LlamaStartProblem.BadImage)]
    [InlineData(2, LlamaStartProblem.DllMissing)]
    [InlineData(12345, LlamaStartProblem.Other)]
    public void Win32ErrorsMap(int error, LlamaStartProblem expected) => Assert.Equal(expected, LlamaStartup.ClassifyWin32(error));

    [Fact]
    public void RetryPolicyBacksOffOnlyForTransientProblems()
    {
        var p = LlamaRetryPolicy.Default;
        Assert.Equal(TimeSpan.FromSeconds(1.5), p.DelayBefore(2, LlamaStartProblem.AccessDenied));
        Assert.Equal(TimeSpan.FromSeconds(3), p.DelayBefore(3, LlamaStartProblem.FileLocked));
        Assert.Equal(TimeSpan.FromSeconds(6), p.DelayBefore(4, LlamaStartProblem.DllInitFailed));
        Assert.Null(p.DelayBefore(5, LlamaStartProblem.AccessDenied)); // gives up after 4 tries
        Assert.Null(p.DelayBefore(2, LlamaStartProblem.OutOfMemory));
        Assert.Null(p.DelayBefore(2, LlamaStartProblem.BlockedByPolicy));
        Assert.Null(p.DelayBefore(2, LlamaStartProblem.Other));
        var capped = new LlamaRetryPolicy(10, TimeSpan.FromSeconds(1), 3, TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(5), capped.DelayBefore(6, LlamaStartProblem.AccessDenied));
    }

    [Fact]
    public void RepairAndBlockedSets()
    {
        Assert.True(LlamaStartup.CanRepair(LlamaStartProblem.AccessDenied));
        Assert.True(LlamaStartup.CanRepair(LlamaStartProblem.DllMissing));
        Assert.True(LlamaStartup.CanRepair(LlamaStartProblem.BadImage));
        Assert.False(LlamaStartup.CanRepair(LlamaStartProblem.OutOfMemory));
        Assert.False(LlamaStartup.CanRepair(LlamaStartProblem.ModelLoadFailed));
        Assert.True(LlamaStartup.IsBlocked(LlamaStartProblem.AccessDenied));
        Assert.False(LlamaStartup.IsBlocked(LlamaStartProblem.Crashed));
    }

    [Fact]
    public void AccessDeniedMessageIsFriendlyWithFolderAndCode()
    {
        var folder = @"C:\Users\me\AppData\Local\Arctolite\AI\runtime\llama-b13002-bin-win-cpu-x64";
        var ex = new LlamaStartException(LlamaStartProblem.AccessDenied, LlamaStartup.StatusAccessDenied, folder, "log");
        Assert.Contains("access was denied", ex.Message);
        Assert.Contains("although all its files are present", ex.Message);
        Assert.DoesNotContain("antivirus", ex.Message); // no evidence of one: never claimed
        Assert.Contains("0xC0000022", ex.Message);
        Assert.Contains(folder, ex.Message);
        Assert.Contains("Try again", ex.Message);
        Assert.Contains("downloads are kept", ex.Message);
        Assert.DoesNotContain("\n", ex.Message);
        Assert.Contains("log", ex.ToString());
    }

    [Fact]
    public void InstallErrorsAreWordedByKind()
    {
        var start = new AIEngineStartException(new LlamaStartException(LlamaStartProblem.AccessDenied, LlamaStartup.StatusAccessDenied, "X", ""));
        Assert.StartsWith("Everything downloaded", AIEngineStartException.Describe(start));
        Assert.DoesNotContain("didn't finish", AIEngineStartException.Describe(start));
        Assert.Equal("Try again", AIEngineStartException.RetryLabel(start));
        var net = new HttpRequestException("timed out");
        Assert.Equal("The download didn't finish: timed out", AIEngineStartException.Describe(net));
        Assert.Equal("Retry", AIEngineStartException.RetryLabel(net));
        var other = new AIEngineStartException(new InvalidOperationException("first\nsecond"));
        Assert.EndsWith("first", other.Message);
    }

    [Fact]
    public void LedgerRoundTripsAndFindsStaleOwners()
    {
        var entries = new[] { new LlamaProcessLedger.Entry(100, 10, 555), new LlamaProcessLedger.Entry(200, 20, 777), new LlamaProcessLedger.Entry(300, 30, 999) };
        var parsed = LlamaProcessLedger.Parse(LlamaProcessLedger.Format(entries) + "garbage line\n-1 2 3\n");
        Assert.Equal(entries, parsed);
        // Owner 10 alive with the same start; 20 gone; 30's pid reused by another process (other start time).
        var stale = LlamaProcessLedger.Stale(parsed, pid => pid switch { 10 => 555, 30 => 1, _ => null });
        Assert.Equal(new[] { 200, 300 }, stale.Select(e => e.ServerPid));
    }

    [Fact]
    public void LedgerReadsOlderThreeFieldLines()
    {
        var parsed = LlamaProcessLedger.Parse("100 10 555\n200 20 777 888\n");
        Assert.Equal(new[] { new LlamaProcessLedger.Entry(100, 10, 555, 0), new LlamaProcessLedger.Entry(200, 20, 777, 888) }, parsed);
    }

    [Fact]
    public void OnlyOurOwnRuntimeServerIsEverEnded()
    {
        var runtimes = Path.Combine(Path.GetTempPath(), "arct", "runtime");
        var ours = Path.Combine(runtimes, "llama-b1-bin-win-cpu-x64", "llama-server.exe");
        var e = new LlamaProcessLedger.Entry(100, 10, 555, 999);
        Assert.True(LlamaProcessLedger.IsOurServer(e, ours, 999, runtimes));
        // The pid now belongs to another process (other start time), or the start time can't be read.
        Assert.False(LlamaProcessLedger.IsOurServer(e, ours, 1000, runtimes));
        Assert.False(LlamaProcessLedger.IsOurServer(e, ours, null, runtimes));
        // Another program's llama-server (LM Studio, Jan…), a look-alike folder, an unknown path, another exe.
        Assert.False(LlamaProcessLedger.IsOurServer(e, Path.Combine(Path.GetTempPath(), "lmstudio", "llama-server.exe"), 999, runtimes));
        Assert.False(LlamaProcessLedger.IsOurServer(e, Path.Combine(runtimes + "-evil", "x", "llama-server.exe"), 999, runtimes));
        Assert.False(LlamaProcessLedger.IsOurServer(e, null, 999, runtimes));
        Assert.False(LlamaProcessLedger.IsOurServer(e, Path.Combine(runtimes, "x", "notepad.exe"), 999, runtimes));
        // Older entries without the server's start time still need the path.
        var old = e with { ServerStartTicks = 0 };
        Assert.True(LlamaProcessLedger.IsOurServer(old, ours, null, runtimes));
        Assert.False(LlamaProcessLedger.IsOurServer(old, Path.Combine(Path.GetTempPath(), "other", "llama-server.exe"), null, runtimes));
    }

    [Fact]
    public void LedgerFileAddRemoveAndKillStaleLeavesOurOwn()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-ledger-" + Guid.NewGuid().ToString("N"));
        try
        {
            var exe = Path.Combine(dir, "runtime", "llama-x", "llama-server.exe");
            var ledger = LlamaProcessLedger.PathFor(exe);
            Assert.Equal(Path.Combine(dir, "runtime", "servers.txt"), ledger);
            LlamaProcessLedger.Add(ledger, 424242);
            Assert.Single(LlamaProcessLedger.Parse(File.ReadAllText(ledger)));
            Assert.Equal(0, LlamaProcessLedger.KillStale(ledger)); // owner (this process) is alive: kept
            Assert.Single(LlamaProcessLedger.Parse(File.ReadAllText(ledger)));
            LlamaProcessLedger.Remove(ledger, 424242);
            Assert.False(File.Exists(ledger));
            File.WriteAllText(ledger, "424243 999999999 1\n"); // owner long gone, server pid not a llama-server
            Assert.Equal(0, LlamaProcessLedger.KillStale(ledger));
            Assert.False(File.Exists(ledger));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void PeMachineReadsHeaders()
    {
        static byte[] Pe(ushort machine)
        {
            var b = new byte[0x100];
            b[0] = (byte)'M'; b[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(b, 0x3C);
            b[0x80] = (byte)'P'; b[0x81] = (byte)'E';
            BitConverter.GetBytes(machine).CopyTo(b, 0x84);
            return b;
        }
        Assert.Equal((ushort)0x8664, AIDownloads.PeMachine(Pe(0x8664)));
        Assert.Equal((ushort)0xAA64, AIDownloads.PeMachine(Pe(0xAA64)));
        Assert.Null(AIDownloads.PeMachine(new byte[0x100]));
        var bad = Pe(0x8664); BitConverter.GetBytes(0x7FFFFFF0).CopyTo(bad, 0x3C);
        Assert.Null(AIDownloads.PeMachine(bad));
    }

    [Fact]
    public void ExpectedMachineAndRuntimeOf()
    {
        Assert.Equal((ushort)0x8664, AIDownloads.ExpectedMachine(AIDownloads.Runtimes["llama-b13002-bin-win-cpu-x64.zip"]));
        Assert.Equal((ushort)0xAA64, AIDownloads.ExpectedMachine(AIDownloads.Runtimes["llama-b13002-bin-win-vulkan-arm64.zip"]));
        Assert.Null(AIDownloads.ExpectedMachine(AIDownloads.Runtimes["llama-b13002-bin-macos-arm64.tar.gz"]));
        var data = Path.Combine(Path.GetTempPath(), "arct-data");
        var rt = AIDownloads.Runtimes["llama-b13002-bin-win-vulkan-x64.zip"];
        Assert.Equal(rt, AIDownloads.RuntimeOf(data, AIDownloads.ServerExe(AIDownloads.RuntimeDir(data, rt))));
        Assert.Null(AIDownloads.RuntimeOf(data, Path.Combine(data, "elsewhere", "llama-server")));
        Assert.Equal("llama-b13002-bin-win-cpu-arm64.zip", AIDownloads.RuntimeFor(System.Runtime.InteropServices.Architecture.Arm64, true, false, false, false)!.Name);
        Assert.Equal("llama-b13002-bin-win-vulkan-x64.zip", AIDownloads.RuntimeFor(System.Runtime.InteropServices.Architecture.X64, true, false, false, true)!.Name);
    }

    [Fact]
    public void VerifyUnpackedCatchesMissingAndShortFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-unpack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "llama-server.exe"), new byte[10]);
            File.WriteAllBytes(Path.Combine(dir, "llama.dll"), new byte[5]);
            var want = new Dictionary<string, long> { ["llama-server.exe"] = 10, ["llama.dll"] = 5 };
            Assert.Null(AIDownloads.VerifyUnpacked(dir, want));
            want["ggml.dll"] = 3;
            Assert.Contains("ggml.dll is missing", AIDownloads.VerifyUnpacked(dir, want));
            want.Remove("ggml.dll"); want["llama.dll"] = 6;
            Assert.Contains("llama.dll", AIDownloads.VerifyUnpacked(dir, want));
            Assert.NotNull(AIDownloads.VerifyUnpacked(dir, new Dictionary<string, long> { ["llama.dll"] = 5 }));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ExtractRuntimeUnpacksEveryDllNextToTheExe()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var zip = Path.Combine(dir, "rt.zip");
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                foreach (var n in new[] { "llama-server.exe", "llama-server-impl.dll", "ggml-base.dll", "ggml-cpu-haswell.dll", "llama.dll", "libomp.dll", "llama-cli-impl.dll", "llama-cli.exe" })
                    using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write("x" + n);
            var target = Path.Combine(dir, "runtime", "rt");
            AIDownloads.ExtractRuntime(zip, target);
            foreach (var n in new[] { "llama-server.exe", "llama-server-impl.dll", "ggml-base.dll", "ggml-cpu-haswell.dll", "llama.dll", "libomp.dll", ".complete" })
                Assert.True(File.Exists(Path.Combine(target, n)), n);
            Assert.False(File.Exists(Path.Combine(target, "llama-cli-impl.dll")));
            Assert.False(Directory.Exists(target + ".tmp"));
            // Unpacking again over an existing folder (the repair path) works.
            AIDownloads.ExtractRuntime(zip, target);
            Assert.True(File.Exists(Path.Combine(target, "llama-server.exe")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
