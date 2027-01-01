using System.Buffers.Binary;
using System.Text;
using Arctolite.Core.Apps.AI;
using Xunit;

namespace Arctolite.Tests;

/// <summary>
/// The managed PE import reader, the dependency resolution over a fake file system (the user's 3.16.2 case: no
/// Visual C++ runtime, reported as 0xC0000022), message selection and the vc_redist decisions.
/// </summary>
public class PeImportsTests
{
    // ───────── a minimal PE built by hand ─────────

    /// <summary>
    /// A minimal PE: DOS header, NT headers (PE32 or PE32+), one section at RVA 0x1000 holding the import descriptors,
    /// the delay-load descriptors and the DLL names. <paramref name="oldDelay"/> writes VC6-style delay descriptors (VAs).
    /// </summary>
    internal static byte[] BuildPe(string[] imports, string[]? delay = null, bool pe64 = true, ushort machine = PeImports.MachineAmd64, bool oldDelay = false)
    {
        delay ??= Array.Empty<string>();
        const int lfanew = 0x80, secRva = 0x1000, secRaw = 0x200;
        ulong imageBase = pe64 ? 0x140000000UL : 0x400000UL;
        int optSize = pe64 ? 240 : 224;
        var sec = new byte[0x600];
        int impAt = 0, delayAt = (imports.Length + 1) * 20, namesAt = delayAt + (delay.Length + 1) * 32;
        int n = namesAt;
        uint NameRva(string name)
        {
            var b = Encoding.ASCII.GetBytes(name);
            b.CopyTo(sec, n);
            uint rva = (uint)(secRva + n);
            n += b.Length + 1;
            return rva;
        }
        for (int i = 0; i < imports.Length; i++)
        {
            int d = impAt + i * 20;
            W32(sec, d, (uint)(secRva + 0x500)); // OriginalFirstThunk (dummy)
            W32(sec, d + 12, NameRva(imports[i]));
            W32(sec, d + 16, (uint)(secRva + 0x500)); // FirstThunk (dummy)
        }
        for (int i = 0; i < delay.Length; i++)
        {
            int d = delayAt + i * 32;
            uint rva = NameRva(delay[i]);
            W32(sec, d, oldDelay ? 0u : 1u);
            W32(sec, d + 4, oldDelay ? (uint)(imageBase + rva) : rva);
            W32(sec, d + 8, (uint)(secRva + 0x500));
        }

        var pe = new byte[secRaw + sec.Length];
        pe[0] = (byte)'M'; pe[1] = (byte)'Z';
        W32(pe, 0x3C, lfanew);
        W32(pe, lfanew, 0x00004550);
        int fh = lfanew + 4;
        W16(pe, fh, machine);
        W16(pe, fh + 2, 1);
        W16(pe, fh + 16, (ushort)optSize);
        int opt = fh + 20;
        W16(pe, opt, pe64 ? (ushort)0x20B : (ushort)0x10B);
        if (pe64) BinaryPrimitives.WriteUInt64LittleEndian(pe.AsSpan(opt + 24), imageBase); else W32(pe, opt + 28, (uint)imageBase);
        W32(pe, opt + (pe64 ? 108 : 92), 16);
        int dirs = opt + (pe64 ? 112 : 96);
        if (imports.Length > 0) { W32(pe, dirs + 8, secRva + (uint)impAt); W32(pe, dirs + 12, (uint)((imports.Length + 1) * 20)); }
        if (delay.Length > 0) { W32(pe, dirs + 13 * 8, (uint)(secRva + delayAt)); W32(pe, dirs + 13 * 8 + 4, (uint)((delay.Length + 1) * 32)); }
        int sh = opt + optSize;
        Encoding.ASCII.GetBytes(".idata").CopyTo(pe, sh);
        W32(pe, sh + 8, (uint)sec.Length); // VirtualSize
        W32(pe, sh + 12, secRva);
        W32(pe, sh + 16, (uint)sec.Length); // SizeOfRawData
        W32(pe, sh + 20, secRaw);
        sec.CopyTo(pe, secRaw);
        return pe;
    }

    static void W16(byte[] b, int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), v);
    static void W32(byte[] b, int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);

    [Fact]
    public void ReadsImportsAndDelayImportsOfPe32Plus()
    {
        var pe = BuildPe(new[] { "KERNEL32.dll", "VCRUNTIME140.dll", "llama-server-impl.dll" }, new[] { "nvcuda.dll" });
        var t = PeImports.Read(pe);
        Assert.NotNull(t);
        Assert.True(t!.Is64);
        Assert.Equal(PeImports.MachineAmd64, t.Machine);
        Assert.Equal(new[] { "KERNEL32.dll", "VCRUNTIME140.dll", "llama-server-impl.dll" }, t.Imports);
        Assert.Equal(new[] { "nvcuda.dll" }, t.DelayImports);
    }

    [Fact]
    public void ReadsPe32AndOldStyleDelayDescriptors()
    {
        var t = PeImports.Read(BuildPe(new[] { "MSVCP140.dll" }, new[] { "dbghelp.dll" }, pe64: false, machine: PeImports.MachineI386, oldDelay: true));
        Assert.NotNull(t);
        Assert.False(t!.Is64);
        Assert.Equal(PeImports.MachineI386, t.Machine);
        Assert.Equal(new[] { "MSVCP140.dll" }, t.Imports);
        Assert.Equal(new[] { "dbghelp.dll" }, t.DelayImports);
    }

    [Fact]
    public void NoImportsIsAnEmptyTable()
    {
        var t = PeImports.Read(BuildPe(Array.Empty<string>(), machine: PeImports.MachineArm64));
        Assert.NotNull(t);
        Assert.Empty(t!.Imports);
        Assert.Equal(PeImports.MachineArm64, t.Machine);
    }

    [Fact]
    public void DuplicateImportsAreListedOnce()
    {
        var t = PeImports.Read(BuildPe(new[] { "KERNEL32.dll", "kernel32.DLL" }));
        Assert.Single(t!.Imports);
    }

    [Fact]
    public void NotAPeOrDamagedIsNullNeverAThrow()
    {
        Assert.Null(PeImports.Read(Array.Empty<byte>()));
        Assert.Null(PeImports.Read(Encoding.ASCII.GetBytes(new string('x', 400))));
        var good = BuildPe(new[] { "KERNEL32.dll", "VCRUNTIME140.dll" }, new[] { "x.dll" });
        var badSig = (byte[])good.Clone();
        badSig[0x80] = (byte)'X';
        Assert.Null(PeImports.Read(badSig));
        var badMagic = (byte[])good.Clone();
        badMagic[0x80 + 24] = 0x99;
        Assert.Null(PeImports.Read(badMagic));
        // Every truncation, and random corruption, comes back as null or a table: never an exception.
        for (int len = 0; len < good.Length; len += 7) _ = PeImports.Read(good.AsSpan(0, len));
        var rnd = new Random(42);
        for (int i = 0; i < 300; i++)
        {
            var c = (byte[])good.Clone();
            for (int k = 0; k < 8; k++) c[rnd.Next(c.Length)] = (byte)rnd.Next(256);
            _ = PeImports.Read(c);
        }
    }

    [Fact]
    public void ReadFileOfAMissingFileIsNull() => Assert.Null(PeImports.ReadFile(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid() + ".dll")));

    // ───────── resolution over a fake PC ─────────

    const string Rt = @"C:\Users\User\AppData\Local\Arctolite\AI\runtime\llama-b13002-bin-win-cpu-x64";
    const string Sys = @"C:\Windows\system32";

    static readonly string[] Crt = { "api-ms-win-crt-heap-l1-1-0.dll", "api-ms-win-crt-runtime-l1-1-0.dll", "api-ms-win-crt-stdio-l1-1-0.dll" };

    /// <summary>llama.cpp b13002's import graph (from its real import tables).</summary>
    static Dictionary<string, byte[]> LlamaFolder(bool pe64 = true)
    {
        string[] I(params string[] names) => names.Concat(Crt).ToArray();
        ushort m = pe64 ? PeImports.MachineAmd64 : PeImports.MachineI386;
        return new(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(Rt, "llama-server.exe")] = BuildPe(I("KERNEL32.dll", "VCRUNTIME140.dll", "llama-server-impl.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "llama-server-impl.dll")] = BuildPe(I("CRYPT32.dll", "KERNEL32.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll", "WS2_32.dll", "ggml-base.dll", "ggml.dll", "llama-common.dll", "llama.dll", "mtmd.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "llama-common.dll")] = BuildPe(I("KERNEL32.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll", "ggml-base.dll", "ggml.dll", "llama.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "llama.dll")] = BuildPe(I("KERNEL32.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll", "ggml-base.dll", "ggml.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "mtmd.dll")] = BuildPe(I("KERNEL32.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "ggml-base.dll", "ggml.dll", "llama.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "ggml.dll")] = BuildPe(I("KERNEL32.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "ggml-base.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "ggml-base.dll")] = BuildPe(I("KERNEL32.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "libomp.dll"), pe64: pe64, machine: m),
            [Path.Combine(Rt, "libomp.dll")] = BuildPe(new[] { "KERNEL32.dll", "PSAPI.DLL" }, pe64: pe64, machine: m),
        };
    }

    static void AddVcRuntime(Dictionary<string, byte[]> files, string dir, bool pe64 = true)
    {
        ushort m = pe64 ? PeImports.MachineAmd64 : PeImports.MachineI386;
        files[Path.Combine(dir, "msvcp140.dll")] = BuildPe(new[] { "KERNEL32.dll", "VCRUNTIME140.dll" }.Concat(Crt).ToArray(), pe64: pe64, machine: m);
        files[Path.Combine(dir, "vcruntime140.dll")] = BuildPe(new[] { "KERNEL32.dll" }.Concat(Crt).ToArray(), pe64: pe64, machine: m);
        files[Path.Combine(dir, "vcruntime140_1.dll")] = BuildPe(new[] { "KERNEL32.dll", "VCRUNTIME140.dll" }, pe64: pe64, machine: m);
    }

    static Dictionary<string, byte[]> SystemFiles()
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in new[] { "kernel32.dll", "crypt32.dll", "ws2_32.dll", "psapi.dll" }) files[Path.Combine(Sys, f)] = BuildPe(Array.Empty<string>());
        return files;
    }

    static DllEnvironment Env(Dictionary<string, byte[]> files, IReadOnlyList<string>? path = null, Func<string, int>? openError = null, IReadOnlyCollection<string>? known = null) =>
        new(Rt, Sys, known ?? new[] { "kernel32.dll" }, path ?? Array.Empty<string>(),
            p => files.ContainsKey(p), p => files.TryGetValue(p, out var b) ? PeImports.Read(b) : null, openError);

    static Dictionary<string, byte[]> Merge(params Dictionary<string, byte[]>[] parts)
    {
        var all = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in parts) foreach (var (k, v) in p) all[k] = v;
        return all;
    }

    [Fact]
    public void UsersPcWithoutVcRuntimeNamesTheMissingDlls()
    {
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(Merge(LlamaFolder(), SystemFiles())));
        Assert.False(report.Clean);
        Assert.Equal(new[] { "MSVCP140.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll" }, report.Missing.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(report.Missing.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal), report.MissingVcRuntime.OrderBy(n => n, StringComparer.Ordinal));
        Assert.True(report.NeedsVcRuntime);
        Assert.Contains("llama-server.exe", report.Missing.Single(m => m.Name == "VCRUNTIME140.dll").NeededBy);
        Assert.Contains("ggml-base.dll", report.Missing.Single(m => m.Name == "MSVCP140.dll").NeededBy);
        Assert.Contains("libomp.dll", report.Scanned); // recursive: ggml-base → libomp
        Assert.Equal(8, report.Scanned.Count);

        // 3.16.2 got 0xC0000022 here and blamed an antivirus; the scan wins.
        var problem = LlamaStartup.Diagnose(LlamaStartup.Classify(LlamaStartup.StatusAccessDenied, ""), report);
        Assert.Equal(LlamaStartProblem.VcRuntimeMissing, problem);
        var ex = new LlamaStartException(problem!.Value, LlamaStartup.StatusAccessDenied, Rt, "log", dependencies: report);
        Assert.Contains("Microsoft Visual C++ Runtime, which isn't installed on this PC", ex.Message);
        Assert.Contains("MSVCP140.dll", ex.Message);
        Assert.Contains("VCRUNTIME140_1.dll", ex.Message);
        Assert.Contains("Install it", ex.Message);
        Assert.Contains("aka.ms/vs/17/release/vc_redist", ex.Message);
        Assert.DoesNotContain("antivirus", ex.Message);
        Assert.DoesNotContain("access", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(LlamaStartup.NeedsVcRuntime(new AIEngineStartException(ex)));
        Assert.False(LlamaStartup.CanRepair(problem.Value)); // unpacking llama.cpp again can't fix it
        Assert.True(LlamaStartup.IsBlocked(problem.Value)); // nor can the CPU build
    }

    [Fact]
    public void VcRuntimeInSystem32IsClean_AndThenAccessDeniedIsTheExitCodes()
    {
        var files = Merge(LlamaFolder(), SystemFiles());
        AddVcRuntime(files, Sys);
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files));
        Assert.True(report.Clean, report.Summary);
        Assert.Contains("msvcp140.dll", report.Scanned, StringComparer.OrdinalIgnoreCase); // checked, not trusted blindly
        Assert.Equal(LlamaStartProblem.AccessDenied, LlamaStartup.Diagnose(LlamaStartProblem.AccessDenied, report));
        var msg = LlamaStartup.Explain(LlamaStartProblem.AccessDenied, LlamaStartup.StatusAccessDenied, Rt, report);
        Assert.Contains("access was denied, although all its files are present", msg);
        Assert.Null(LlamaStartup.Diagnose(null, report)); // before a start: nothing to say
    }

    [Fact]
    public void VcRuntimeOnPathCountsAsFound()
    {
        var files = Merge(LlamaFolder(), SystemFiles());
        AddVcRuntime(files, @"C:\Tools\bin");
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files, path: new[] { @"C:\Other", @"C:\Tools\bin" }));
        Assert.True(report.Clean, report.Summary);
    }

    [Fact]
    public void VcRuntimeThatCantBeOpenedIsNamedAndFixedByReinstalling()
    {
        // A copy the loader finds first but can't map: the real reason for a 0xC0000022 start.
        var files = Merge(LlamaFolder(), SystemFiles());
        AddVcRuntime(files, Sys);
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files, openError: p => p.EndsWith("vcruntime140.dll", StringComparison.OrdinalIgnoreCase) ? 5 : 0));
        Assert.Empty(report.Missing);
        Assert.True(report.NeedsVcRuntime);
        Assert.Equal(LlamaStartProblem.VcRuntimeMissing, LlamaStartup.Diagnose(LlamaStartProblem.AccessDenied, report));
        var msg = LlamaStartup.VcRuntimeText(report);
        Assert.Contains("isn't working", msg);
        Assert.Contains("VCRUNTIME140.dll", msg);
        Assert.Contains("access denied", msg);
    }

    [Fact]
    public void ThirtyTwoBitVcRuntimeIsUnusableFor64BitEngine()
    {
        var files = Merge(LlamaFolder(), SystemFiles());
        AddVcRuntime(files, Sys, pe64: false);
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files));
        Assert.True(report.NeedsVcRuntime);
        Assert.All(report.RefusedVcRuntime, r => Assert.Equal(216, r.Error));
    }

    [Fact]
    public void AFileMissingFromTheFolderIsDllMissingByName()
    {
        var files = Merge(LlamaFolder(), SystemFiles());
        AddVcRuntime(files, Sys);
        files.Remove(Path.Combine(Rt, "llama.dll"));
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files));
        Assert.Equal("llama.dll", Assert.Single(report.Missing).Name);
        Assert.False(report.NeedsVcRuntime);
        var p = LlamaStartup.Diagnose(LlamaStartProblem.AccessDenied, report);
        Assert.Equal(LlamaStartProblem.DllMissing, p);
        Assert.True(LlamaStartup.CanRepair(p!.Value)); // unpacking again restores it
        var msg = LlamaStartup.Explain(p.Value, LlamaStartup.StatusDllNotFound, Rt, report);
        Assert.Contains("missing: llama.dll", msg);
        Assert.DoesNotContain("antivirus", msg);
    }

    [Fact]
    public void KnownDllsAndApiSetsResolveWithoutFiles()
    {
        var files = LlamaFolder();
        AddVcRuntime(files, Sys);
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files, known: new[] { "KERNEL32.dll", "crypt32.dll", "ws2_32.dll", "psapi.dll" }));
        Assert.True(report.Clean, report.Summary);
        Assert.True(RuntimeDependencies.IsApiSet("api-ms-win-crt-runtime-l1-1-0.dll"));
        Assert.True(RuntimeDependencies.IsApiSet("EXT-MS-win-foo.dll"));
        Assert.False(RuntimeDependencies.IsApiSet("apims.dll"));
    }

    [Fact]
    public void MissingDelayLoadedDllsDontStopTheStart()
    {
        var files = Merge(SystemFiles());
        AddVcRuntime(files, Sys);
        files[Path.Combine(Rt, "llama-server.exe")] = BuildPe(new[] { "KERNEL32.dll" }, new[] { "nvcuda.dll" });
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files));
        Assert.True(report.Clean);
        Assert.Equal("nvcuda.dll", Assert.Single(report.MissingDelayLoaded).Name);
    }

    [Fact]
    public void CyclesEndAndTheRootItselfIsChecked()
    {
        var files = SystemFiles();
        files[Path.Combine(Rt, "llama-server.exe")] = BuildPe(new[] { "a.dll" });
        files[Path.Combine(Rt, "a.dll")] = BuildPe(new[] { "b.dll" });
        files[Path.Combine(Rt, "b.dll")] = BuildPe(new[] { "a.dll", "KERNEL32.dll" });
        Assert.True(RuntimeDependencies.Scan("llama-server.exe", Env(files)).Clean);

        var none = RuntimeDependencies.Scan("llama-server.exe", Env(SystemFiles()));
        Assert.Equal("llama-server.exe", Assert.Single(none.Missing).Name);

        var damaged = SystemFiles();
        damaged[Path.Combine(Rt, "llama-server.exe")] = new byte[100];
        var d = RuntimeDependencies.Scan("llama-server.exe", Env(damaged));
        Assert.Equal("llama-server.exe", Assert.Single(d.Damaged));
        Assert.Equal(LlamaStartProblem.BadImage, LlamaStartup.Diagnose(LlamaStartProblem.AccessDenied, d));
    }

    [Fact]
    public void ARefusedFolderFileIsNamed()
    {
        var files = Merge(LlamaFolder(), SystemFiles());
        AddVcRuntime(files, Sys);
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(files, openError: p => p.EndsWith("ggml.dll", StringComparison.OrdinalIgnoreCase) ? 5 : 0));
        Assert.Equal(LlamaStartProblem.AccessDenied, LlamaStartup.Diagnose(LlamaStartProblem.AccessDenied, report));
        var msg = LlamaStartup.Explain(LlamaStartProblem.AccessDenied, LlamaStartup.StatusAccessDenied, Rt, report);
        Assert.Contains("couldn't open ggml.dll", msg);
        Assert.DoesNotContain("although all its files are present", msg);
    }

    [Fact]
    public void ProblemsFromARunningServerAreKept()
    {
        var report = RuntimeDependencies.Scan("llama-server.exe", Env(Merge(LlamaFolder(), SystemFiles())));
        Assert.Equal(LlamaStartProblem.OutOfMemory, LlamaStartup.Diagnose(LlamaStartProblem.OutOfMemory, report));
        Assert.Equal(LlamaStartProblem.ModelLoadFailed, LlamaStartup.Diagnose(LlamaStartProblem.ModelLoadFailed, report));
        Assert.Equal(LlamaStartProblem.DllMissing, LlamaStartup.Diagnose(LlamaStartProblem.DllMissing, null)); // no scan: the exit code
        Assert.Equal(LlamaStartProblem.VcRuntimeMissing, LlamaStartup.Diagnose(null, report)); // before a start
    }

    [Fact]
    public void RepairOnlyWhenLlamaCppsOwnFilesAreMissing()
    {
        DependencyReport Missing(params string[] names) => DependencyReport.Empty with { Missing = names.Select(n => new MissingDll(n, new[] { "x.dll" })).ToList() };
        Assert.True(RuntimeDependencies.RepairCanHelp(null));
        Assert.True(RuntimeDependencies.RepairCanHelp(DependencyReport.Empty));
        Assert.True(RuntimeDependencies.RepairCanHelp(Missing("llama.dll")));
        Assert.True(RuntimeDependencies.RepairCanHelp(Missing("vulkan-1.dll", "ggml-base.dll")));
        Assert.False(RuntimeDependencies.RepairCanHelp(Missing("vulkan-1.dll")));
        Assert.False(RuntimeDependencies.RepairCanHelp(Missing("MSVCP140.dll", "llama.dll"))); // the VC++ runtime first
    }

    [Theory]
    [InlineData("MSVCP140.dll", true)]
    [InlineData("msvcp140_1.dll", true)]
    [InlineData("msvcp140_atomic_wait.dll", true)]
    [InlineData("VCRUNTIME140.dll", true)]
    [InlineData("vcruntime140_1.dll", true)]
    [InlineData("vcomp140.dll", true)]
    [InlineData("ucrtbase.dll", false)]
    [InlineData("llama.dll", false)]
    public void VcRuntimeNames(string name, bool vc) => Assert.Equal(vc, RuntimeDependencies.IsVcRuntime(name));

    /// <summary>
    /// The real llama.cpp b13002 Windows files, when a folder of them is given (ARCTOLITE_LLAMA_WIN_DIR): with no
    /// System32 at all, exactly the Visual C++ runtime and Windows' own DLLs are missing.
    /// </summary>
    [Fact]
    public void RealLlamaBuildImports()
    {
        var dir = Environment.GetEnvironmentVariable("ARCTOLITE_LLAMA_WIN_DIR");
        if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "llama-server.exe"))) return;
        var exe = PeImports.ReadFile(Path.Combine(dir, "llama-server.exe"));
        Assert.NotNull(exe);
        Assert.Contains("VCRUNTIME140.dll", exe!.Imports);
        Assert.Contains("llama-server-impl.dll", exe.Imports);
        var env = new DllEnvironment(dir, null, new[] { "kernel32.dll", "crypt32.dll", "ws2_32.dll", "psapi.dll", "advapi32.dll" }, Array.Empty<string>(), File.Exists, PeImports.ReadFile);
        var report = RuntimeDependencies.Scan("llama-server.exe", env);
        Assert.Equal(new[] { "MSVCP140.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll" }, report.Missing.Select(m => m.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        Assert.Contains("libomp.dll", report.Scanned);
    }
}

/// <summary>vc_redist: which installer, exit codes, Microsoft's signer.</summary>
public class VcRedistTests
{
    [Theory]
    [InlineData(0, VcRedistOutcome.Installed, true)]
    [InlineData(1638, VcRedistOutcome.AlreadyInstalled, true)]
    [InlineData(3010, VcRedistOutcome.RestartNeeded, true)]
    [InlineData(1641, VcRedistOutcome.RestartNeeded, true)]
    [InlineData(1602, VcRedistOutcome.Cancelled, false)]
    [InlineData(1223, VcRedistOutcome.Cancelled, false)]
    [InlineData(1618, VcRedistOutcome.Busy, false)]
    [InlineData(1603, VcRedistOutcome.Failed, false)]
    [InlineData(-1, VcRedistOutcome.Failed, false)]
    public void ExitCodes(int code, VcRedistOutcome outcome, bool ok)
    {
        Assert.Equal(outcome, VcRedist.Interpret(code));
        Assert.Equal(ok, VcRedist.Succeeded(VcRedist.Interpret(code)));
        var text = VcRedist.Describe(outcome, code, VcRedist.X64Url);
        if (!ok && outcome != VcRedistOutcome.Busy) Assert.Contains(VcRedist.X64Url, text); // the manual link as a fallback
        if (ok) Assert.Contains("Starting the AI engine", text);
    }

    [Fact]
    public void InstallerForThisProcessor()
    {
        Assert.Equal("https://aka.ms/vs/17/release/vc_redist.x64.exe", VcRedist.UrlFor(System.Runtime.InteropServices.Architecture.X64));
        Assert.Equal("https://aka.ms/vs/17/release/vc_redist.arm64.exe", VcRedist.UrlFor(System.Runtime.InteropServices.Architecture.Arm64));
        Assert.Null(VcRedist.UrlFor(System.Runtime.InteropServices.Architecture.X86));
        Assert.Equal("vc_redist.arm64.exe", VcRedist.FileNameFor(System.Runtime.InteropServices.Architecture.Arm64));
        Assert.Equal("/install /passive /norestart", VcRedist.Arguments);
    }

    [Theory]
    [InlineData("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", true)]
    [InlineData("C=US, S=Washington, L=Redmond, O=Microsoft Corporation, CN=Microsoft Corporation", true)]
    [InlineData("CN=Microsoft Corporation, O=Evil Ltd, C=US", false)]
    [InlineData("CN=Evil, O=Microsoft Corporation", false)]
    [InlineData("CN=\"Microsoft Corporation, Inc\", O=Microsoft Corporation", false)]
    [InlineData("CN=Microsoft Corporation Fake, O=Microsoft Corporation", false)]
    [InlineData("CN=Microsoft Corporation + CN=Evil, O=Microsoft Corporation", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void MicrosoftSigner(string? subject, bool ok) => Assert.Equal(ok, VcRedist.IsMicrosoftSubject(subject));
}
