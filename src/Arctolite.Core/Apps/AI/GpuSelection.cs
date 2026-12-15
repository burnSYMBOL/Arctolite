using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI;

/// <summary>A display adapter as Windows reports it (DXGI): name, PCI vendor, memory.</summary>
public sealed record GpuAdapter(string Description, uint VendorId, uint DeviceId, long DedicatedBytes, long SharedBytes, bool Software);

/// <summary>A device llama.cpp's Vulkan build can use (one line of <c>llama-server --list-devices</c>).</summary>
public sealed record VulkanDevice(string Name, string Description, long TotalMiB, long FreeMiB);

/// <summary>
/// 3.19: whether this PC has a graphics chip worth trying for the model, and which device llama.cpp sees. Two cheap
/// checks before anything is downloaded — a capable adapter (DXGI) and the Vulkan loader (vulkan-1.dll in System32)
/// — then, with the Vulkan build unpacked, its own device list (<c>--list-devices</c>, run once and cached).
/// </summary>
public static class GpuSelection
{
    public const uint Intel = 0x8086, Amd = 0x1002, AmdAti = 0x1022, Nvidia = 0x10DE, Microsoft = 0x1414;

    /// <summary>Headroom beyond the model's own memory (context, compute buffers).</summary>
    public const long Headroom = 512L * 1024 * 1024;

    /// <summary>
    /// Whether <paramref name="a"/> is worth running the model on: not a software adapter; Intel's Iris Xe / Arc / UHD
    /// / Xe chips (older "HD Graphics" are rarely faster than the processor), any AMD or NVIDIA GPU; and enough memory
    /// for the model (an integrated chip uses shared system memory).
    /// </summary>
    public static bool Capable(GpuAdapter a, long modelBytes)
    {
        if (a.Software || a.VendorId == Microsoft) return false;
        bool family = a.VendorId switch
        {
            Intel => Regex.IsMatch(a.Description, @"\b(Iris|Arc|UHD|Xe)\b|^Intel\(R\) Graphics\b", RegexOptions.IgnoreCase), // "Intel(R) Graphics": Core Ultra
            Amd or AmdAti or Nvidia => true,
            _ => false,
        };
        if (!family) return false;
        long memory = a.DedicatedBytes + a.SharedBytes;
        return memory >= modelBytes + Headroom;
    }

    /// <summary>The adapter to try (most dedicated memory first, then most memory), or null when none is capable or Vulkan isn't installed.</summary>
    public static GpuAdapter? Candidate(IReadOnlyList<GpuAdapter> adapters, bool vulkanLoader, long modelBytes)
    {
        if (!vulkanLoader) return null;
        return adapters.Where(a => Capable(a, modelBytes))
            .OrderByDescending(a => a.DedicatedBytes).ThenByDescending(a => a.DedicatedBytes + a.SharedBytes).FirstOrDefault();
    }

    static readonly Regex DeviceLine = new(@"^\s+(?<name>[^\s:]+):\s+(?<desc>.+?)\s+\((?<total>\d+)\s+MiB,\s+(?<free>\d+)\s+MiB free\)\s*$", RegexOptions.CultureInvariant);

    /// <summary>Reads <c>--list-devices</c> output ("Available devices:" then "  Vulkan0: Intel(R) Iris(R) Xe Graphics (8079 MiB, 7600 MiB free)").</summary>
    public static IReadOnlyList<VulkanDevice> ParseListDevices(string output)
    {
        var list = new List<VulkanDevice>();
        foreach (var raw in output.Replace("\r", "").Split('\n'))
        {
            var m = DeviceLine.Match(raw);
            if (!m.Success) continue;
            list.Add(new VulkanDevice(m.Groups["name"].Value, m.Groups["desc"].Value.Trim(),
                long.Parse(m.Groups["total"].Value, CultureInfo.InvariantCulture), long.Parse(m.Groups["free"].Value, CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Software renderers some PCs expose through Vulkan (never faster than the processor).</summary>
    public static bool SoftwareDevice(VulkanDevice d) =>
        Regex.IsMatch(d.Description, @"llvmpipe|lavapipe|SwiftShader|Microsoft Basic Render|Direct3D12|Dozen", RegexOptions.IgnoreCase);

    /// <summary>The Vulkan device the model would run on (a real GPU with room for it), or null.</summary>
    public static VulkanDevice? UsableDevice(IReadOnlyList<VulkanDevice> devices, long modelBytes) =>
        devices.Where(d => d.Name.StartsWith("Vulkan", StringComparison.OrdinalIgnoreCase) && !SoftwareDevice(d) && d.TotalMiB * 1024L * 1024 >= modelBytes + Headroom)
            .OrderByDescending(d => d.TotalMiB).FirstOrDefault();

    // ---------------------------------------------------------------- this PC

    /// <summary>The Vulkan loader Windows' graphics drivers install (System32\vulkan-1.dll); false elsewhere.</summary>
    public static bool VulkanLoaderPresent()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll")); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// The display adapters (DXGI, IDXGIFactory1::EnumAdapters1 + GetDesc1); empty off Windows or when DXGI can't be
    /// used. Blocking but quick (no device is created).
    /// </summary>
    public static IReadOnlyList<GpuAdapter> Adapters()
    {
        var list = new List<GpuAdapter>();
        if (!OperatingSystem.IsWindows()) return list;
        IntPtr factory = IntPtr.Zero;
        try
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            if (Dxgi.CreateDXGIFactory1(ref iid, out factory) < 0 || factory == IntPtr.Zero) return list;
            var enumAdapters = Method<Dxgi.EnumAdapters1Fn>(factory, 12);
            for (uint i = 0; i < 16; i++)
            {
                if (enumAdapters(factory, i, out var adapter) < 0 || adapter == IntPtr.Zero) break; // DXGI_ERROR_NOT_FOUND ends the list
                try
                {
                    if (Method<Dxgi.GetDesc1Fn>(adapter, 10)(adapter, out var d) >= 0)
                        list.Add(new GpuAdapter(d.Description ?? "", d.VendorId, d.DeviceId, (long)(ulong)d.DedicatedVideoMemory,
                            (long)(ulong)d.SharedSystemMemory, (d.Flags & 2) != 0)); // DXGI_ADAPTER_FLAG_SOFTWARE
                }
                finally { Release(adapter); }
            }
        }
        catch (Exception ex) { LlamaStartup.Note("AI: graphics adapters: " + ex.Message); }
        finally { if (factory != IntPtr.Zero) Release(factory); }
        return list;
    }

    static T Method<T>(IntPtr com, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * IntPtr.Size));

    static void Release(IntPtr com)
    {
        try { Method<Dxgi.ReleaseFn>(com, 2)(com); } catch (Exception) { }
    }

    static class Dxgi
    {
        [DllImport("dxgi.dll", ExactSpelling = true)]
        public static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int EnumAdapters1Fn(IntPtr self, uint index, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int GetDesc1Fn(IntPtr self, out AdapterDesc1 desc);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct AdapterDesc1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId, DeviceId, SubSysId, Revision;
            public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }
    }

    /// <summary>
    /// Runs the Vulkan build's <c>llama-server --list-devices</c> (no model, exits at once; killed after
    /// <paramref name="timeout"/>) and returns what it printed, or null when it couldn't run.
    /// </summary>
    public static async Task<string?> ListDevicesAsync(string serverExe, TimeSpan timeout, CancellationToken ct)
    {
        if (!File.Exists(serverExe)) return null;
        var psi = new ProcessStartInfo(serverExe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(serverExe)!, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("--list-devices");
        foreach (var k in psi.Environment.Keys.Where(k => k.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("GGML_", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(k);
        psi.Environment["LLAMA_OFFLINE"] = "1";
        using var p = new Process { StartInfo = psi };
        var output = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        try
        {
            if (!QuietStart.Run(p.Start)) return null;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception) { }
                ct.ThrowIfCancellationRequested();
                LlamaStartup.Note("AI: --list-devices took too long");
                return null;
            }
            p.WaitForExit(); // flushes the redirected output
            lock (output) return output.ToString();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            LlamaStartup.Note("AI: --list-devices: " + ex.Message);
            return null;
        }
    }
}

/// <summary>
/// 3.19 Settings › AI › Processor = Automatic: the graphics chip is used when the one-time speed check found it at
/// least <see cref="MinGain"/>× faster per typical answer (reading ~1,200 prompt tokens and writing ~250). The same
/// rule holds on battery: an integrated chip that finishes an answer clearly sooner also uses less energy for it, and
/// one that isn't clearly faster isn't worth its extra power.
/// </summary>
public static class ProcessorChoice
{
    public const double MinGain = 1.2;
    public const int TypicalPromptTokens = 1200, TypicalAnswerTokens = 250;

    /// <summary>Seconds a typical answer takes at these speeds (null without both).</summary>
    public static double? AnswerSeconds(double promptPerSecond, double writePerSecond) =>
        promptPerSecond > 0 && writePerSecond > 0 ? TypicalPromptTokens / promptPerSecond + TypicalAnswerTokens / writePerSecond : null;

    static bool Ok(BenchmarkResult? r) => r is { Error: null } && AnswerSeconds(r.PromptTokensPerSecond, r.TokensPerSecond) is not null;

    /// <summary>True: the graphics chip is clearly faster. False: it failed, wasn't measured, or isn't ≥ <see cref="MinGain"/>× faster.</summary>
    public static bool GpuWins(BenchmarkResult? cpu, BenchmarkResult? gpu)
    {
        if (!Ok(gpu)) return false;
        if (!Ok(cpu)) return false; // nothing to compare with: stay on the path that's known to work
        double c = AnswerSeconds(cpu!.PromptTokensPerSecond, cpu.TokensPerSecond)!.Value;
        double g = AnswerSeconds(gpu!.PromptTokensPerSecond, gpu.TokensPerSecond)!.Value;
        return c >= g * MinGain;
    }

    /// <summary>
    /// Whether to run on the graphics chip: the user's choice, or (Automatic) the remembered result for this model —
    /// only when that result is current and the Vulkan build is unpacked.
    /// </summary>
    public static bool UseGpu(AIProcessor setting, AccelState state, string modelStamp, bool vulkanInstalled) => setting switch
    {
        AIProcessor.GraphicsChip => true,
        AIProcessor.Processor => false,
        _ => vulkanInstalled && state.AutoGpuFor(modelStamp),
    };
}

/// <summary>
/// What the one-time check found (accel.json in the AI data folder): the adapter, whether a capable graphics chip
/// exists, the devices llama.cpp's Vulkan build sees, and per model the measured speeds and the decision. Read and
/// written off the UI thread.
/// </summary>
public sealed class AccelState
{
    public int Version { get; set; } = 1;
    /// <summary>llama.cpp build the devices were checked with (a new build checks again).</summary>
    public string Build { get; set; } = "";
    /// <summary>The adapter that was checked ("" = none capable).</summary>
    public string Adapter { get; set; } = "";
    /// <summary>Null = not checked yet; false = no graphics chip worth trying (or Vulkan missing / failed).</summary>
    public bool? GpuCapable { get; set; }
    public string? VulkanDevice { get; set; }
    /// <summary>Why the graphics chip isn't used (shown in Settings), when it isn't.</summary>
    public string? GpuNote { get; set; }
    public List<AccelSpeeds> Models { get; set; } = new();

    /// <summary>The measurements for one model.</summary>
    public sealed class AccelSpeeds
    {
        public string Model { get; set; } = "";
        public double CpuPrompt { get; set; }
        public double CpuWrite { get; set; }
        public double GpuPrompt { get; set; }
        public double GpuWrite { get; set; }
        public string? GpuError { get; set; }
        public bool UseGpu { get; set; }
        public DateTimeOffset Measured { get; set; }
    }

    public AccelSpeeds? For(string modelStamp) => Models.FirstOrDefault(m => m.Model == modelStamp);

    public bool AutoGpuFor(string modelStamp) => Build == AIDownloads.LlamaBuild && GpuCapable == true && For(modelStamp) is { UseGpu: true };

    /// <summary>Whether Automatic still has to check this PC (devices) or measure this model.</summary>
    public bool NeedsCheck(string modelStamp) =>
        Build != AIDownloads.LlamaBuild || GpuCapable is null || (GpuCapable == true && For(modelStamp) is null);

    /// <summary>Records a speed test (either result may be missing) and decides for this model.</summary>
    public AccelSpeeds Record(string modelStamp, BenchmarkResult? cpu, BenchmarkResult? gpu, DateTimeOffset now)
    {
        var e = For(modelStamp);
        if (e is null) { e = new AccelSpeeds { Model = modelStamp }; Models.Add(e); }
        if (cpu is { Error: null }) { e.CpuPrompt = cpu.PromptTokensPerSecond; e.CpuWrite = cpu.TokensPerSecond; }
        if (gpu is not null)
        {
            e.GpuError = gpu.Error;
            if (gpu.Error is null) { e.GpuPrompt = gpu.PromptTokensPerSecond; e.GpuWrite = gpu.TokensPerSecond; }
        }
        var c = e.CpuWrite > 0 ? new BenchmarkResult(false, e.CpuPrompt, e.CpuWrite, null) : null;
        var g = e.GpuError is null && e.GpuWrite > 0 ? new BenchmarkResult(true, e.GpuPrompt, e.GpuWrite, null) : null;
        e.UseGpu = ProcessorChoice.GpuWins(c, g);
        e.Measured = now;
        if (Models.Count > 8) Models.RemoveAt(0);
        return e;
    }

    /// <summary>The graphics chip failed for this model (start, warm-up or answer): the processor from now on, remembered.</summary>
    public void RecordGpuFailure(string modelStamp, string error, DateTimeOffset now)
    {
        var e = For(modelStamp);
        if (e is null) { e = new AccelSpeeds { Model = modelStamp }; Models.Add(e); }
        e.GpuError = error.Length > 300 ? error[..300] : error;
        e.UseGpu = false;
        e.Measured = now;
    }

    /// <summary>"Processor 14 / 9.5 tokens/s, graphics chip 160 / 18 tokens/s (reading / writing): using the graphics chip".</summary>
    public string? Summary(string modelStamp)
    {
        var e = For(modelStamp);
        if (e is null)
            return GpuCapable == false && !string.IsNullOrEmpty(GpuNote) ? GpuNote : null;
        var parts = new List<string>();
        if (e.CpuWrite > 0) parts.Add($"processor {Speed(e.CpuPrompt)} / {Speed(e.CpuWrite)}");
        if (e.GpuError is null && e.GpuWrite > 0) parts.Add($"graphics chip {Speed(e.GpuPrompt)} / {Speed(e.GpuWrite)}");
        var text = parts.Count == 0 ? "" : "Measured on this PC (tokens/s reading / writing): " + string.Join(", ", parts) + ". ";
        if (e.GpuError is not null) text += "The graphics chip couldn't run the model. ";
        text += e.UseGpu ? "Automatic uses the graphics chip." : "Automatic uses the processor.";
        return text;
    }

    static string Speed(double v) => v >= 100 ? v.ToString("0", CultureInfo.InvariantCulture) : v.ToString("0.#", CultureInfo.InvariantCulture);

    public static AccelState Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<AccelState>(File.ReadAllText(path)) is { } s)
            {
                s.Models ??= new();
                s.Build ??= "";
                s.Adapter ??= "";
                return s;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new AccelState();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LlamaStartup.Note("AI: accel.json: " + ex.Message); }
    }
}
