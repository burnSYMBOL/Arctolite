using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Arctolite.Core.Apps.AI;

/// <summary>A file the engine downloads, pinned by size and SHA-256.</summary>
public sealed record AIAsset(string Name, string Url, long Size, string Sha256, string Folder);

/// <summary>
/// What Arctolite AI downloads, pinned: llama.cpp's official prebuilt llama-server (release b13002) for this PC
/// (Windows x64/ARM64 CPU builds ship every x86 ISA variant — AVX2 included — and pick the best at run time; the
/// Vulkan builds are only fetched when the graphics chip is to be used), and Gemma 3 1B instruction-tuned, Q4_K_M.
/// Downloads resume (HTTP Range into a .part file), are verified by SHA-256 and are moved into place only when
/// complete; archives are unpacked into a versioned folder that appears atomically.
/// </summary>
public static class AIDownloads
{
    public const string LlamaBuild = "b13002";
    const string Release = "https://github.com/ggml-org/llama.cpp/releases/download/" + LlamaBuild + "/";

    /// <summary>Gemma is released under Google's Gemma Terms of Use; the setup screen shows this link before downloading.</summary>
    public const string GemmaTermsUrl = "https://ai.google.dev/gemma/terms";
    public const string GemmaProhibitedUseUrl = "https://ai.google.dev/gemma/prohibited_use_policy";

    public static readonly AIAsset Model = new("gemma-3-1b-it-Q4_K_M.gguf",
        "https://huggingface.co/ggml-org/gemma-3-1b-it-GGUF/resolve/main/gemma-3-1b-it-Q4_K_M.gguf",
        806_058_240, "8ccc5cd1f1b3602548715ae25a66ed73fd5dc68a210412eea643eb20eb75a135", "models");

    static AIAsset Rt(string file, long size, string sha) => new(file, Release + file, size, sha, "runtime");

    /// <summary>Every pinned runtime archive (name → asset).</summary>
    public static readonly IReadOnlyDictionary<string, AIAsset> Runtimes = new[]
    {
        Rt("llama-b13002-bin-win-cpu-x64.zip", 25_611_608, "1828900b9eb96130717f720291b344f5936c8c233ed94523dd680af0d8140f23"),
        Rt("llama-b13002-bin-win-cpu-arm64.zip", 13_545_544, "2bad341ee8c8862126fd17170971a998f6fb5aeeb54f9e4a803677b16f8d3201"),
        Rt("llama-b13002-bin-win-vulkan-x64.zip", 38_612_643, "3729ce9cdafa2d819e2c9cdbbcec3332666170201ce9d6924d84e99046dc124d"),
        Rt("llama-b13002-bin-win-vulkan-arm64.zip", 26_106_267, "4cb14855dd9ce96ef47fd0652e7f7294ee308085c97e219bac6bbef301be0cb8"),
        Rt("llama-b13002-bin-macos-arm64.tar.gz", 17_079_040, "b5bed83367d570b3ba97f44b72c0b7a3a91d1d1200ee6d6036282cf1e4fb6d5d"),
        Rt("llama-b13002-bin-macos-x64.tar.gz", 12_796_820, "9e630704fcb0068dc318f77877b11535bb88c19a200cbc74133d541fa8badb25"),
        Rt("llama-b13002-bin-ubuntu-x64.tar.gz", 23_788_288, "8d88cbbc5b1b9aa4071163146145c8099e3fb920c9b95dcb8c2efabc1f3a0bbf"),
        Rt("llama-b13002-bin-ubuntu-arm64.tar.gz", 19_331_019, "b9be1e7a4f727350f23c810c9b58a5d233e1ebf95965d12d4541646657909f2a"),
        Rt("llama-b13002-bin-ubuntu-vulkan-x64.tar.gz", 36_525_023, "a29daa218a0d97d88371fbac51d4ec51be214bd6a807f77a3d18e497b825b3d1"),
        Rt("llama-b13002-bin-ubuntu-vulkan-arm64.tar.gz", 29_319_932, "04af621411ceb32ac87e8c754ed18c60812ff7e1f35f707a8e1431d2ab7ec522"),
    }.ToDictionary(a => a.Name);

    /// <summary>Stands for the llama.cpp that comes with the app (<see cref="AIHost.BundledRuntime"/>): nothing to download.</summary>
    static readonly AIAsset Bundled = new("llama.cpp (built in)", "", 0, "", "runtime");

    /// <summary>The llama.cpp build for this OS and processor (the Vulkan one when <paramref name="gpu"/>); null when there's none.</summary>
    public static AIAsset? RuntimeFor(bool gpu) => AIHost.BundledRuntime is not null ? Bundled : RuntimeFor(RuntimeInformation.OSArchitecture, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux(), gpu);

    public static AIAsset? RuntimeFor(Architecture arch, bool windows, bool mac, bool linux, bool gpu)
    {
        string? a = arch switch { Architecture.X64 => "x64", Architecture.Arm64 => "arm64", _ => null };
        if (a is null) return null;
        string? name = windows ? $"llama-{LlamaBuild}-bin-win-{(gpu ? "vulkan" : "cpu")}-{a}.zip"
            : mac ? $"llama-{LlamaBuild}-bin-macos-{a}.tar.gz" // Metal is built in; -ngl decides
            : linux ? $"llama-{LlamaBuild}-bin-ubuntu-{(gpu ? "vulkan-" : "")}{a}.tar.gz"
            : null;
        return name is not null && Runtimes.TryGetValue(name, out var asset) ? asset : null;
    }

    /// <summary>The folder an archive is unpacked into (named after it, so a new build never mixes with an old one).</summary>
    public static string RuntimeDir(string dataDir, AIAsset runtime) => ReferenceEquals(runtime, Bundled) && AIHost.BundledRuntime is { } own ? own : Path.Combine(dataDir, "runtime", runtime.Name.Replace(".tar.gz", "").Replace(".zip", ""));

    public static string ServerExe(string runtimeDir) => Path.Combine(runtimeDir, OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server");

    public static string ModelPath(string dataDir) => Path.Combine(dataDir, Model.Folder, Model.Name);

    public static bool RuntimeInstalled(string dataDir, AIAsset runtime) => ReferenceEquals(runtime, Bundled) ? File.Exists(ServerExe(RuntimeDir(dataDir, runtime))) :
        File.Exists(Path.Combine(RuntimeDir(dataDir, runtime), ".complete")) && File.Exists(ServerExe(RuntimeDir(dataDir, runtime)));

    /// <summary>
    /// Downloads <paramref name="asset"/> to <paramref name="destination"/>: resumes a .part file left by an earlier
    /// try (HTTP Range), checks size and SHA-256, then moves it into place. A bad file is deleted and an exception thrown.
    /// </summary>
    public static async Task DownloadAsync(HttpClient http, AIAsset asset, string destination, IProgress<DownloadProgress>? progress, string what, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var part = destination + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > asset.Size) { File.Delete(part); have = 0; }
        if (have < asset.Size)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, asset.Url);
            req.Headers.TryAddWithoutValidation("User-Agent", Tools.ToolHttp.UserAgent);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (have > 0 && resp.StatusCode != System.Net.HttpStatusCode.PartialContent)
            {
                // The server ignored the range: start over.
                have = 0;
                if ((int)resp.StatusCode is < 200 or > 299) resp.EnsureSuccessStatusCode();
            }
            else resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            var buf = new byte[1 << 17];
            long done = have;
            long lastReport = 0;
            int r;
            progress?.Report(new DownloadProgress(what, done, asset.Size));
            while ((r = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, r), ct).ConfigureAwait(false);
                done += r;
                if (done > asset.Size) throw new InvalidDataException($"{asset.Name} is bigger than expected");
                if (done - lastReport >= 1 << 20 || done == asset.Size) { lastReport = done; progress?.Report(new DownloadProgress(what, done, asset.Size)); }
            }
        }
        if (new FileInfo(part).Length != asset.Size) throw new IOException($"{asset.Name}: download incomplete ({new FileInfo(part).Length:N0} of {asset.Size:N0} bytes)");
        var hash = await Sha256Async(part, ct).ConfigureAwait(false);
        if (!hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new InvalidDataException($"{asset.Name} failed its SHA-256 check (got {hash}); it was deleted, please try again");
        }
        File.Move(part, destination, overwrite: true);
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var h = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(h);
    }

    /// <summary>
    /// Whether an archive member is needed to run llama-server: the server, the shared libraries and licences. The
    /// dozens of other tools (llama-cli, llama-bench, …) and their *-impl libraries are skipped to save disk.
    /// </summary>
    public static bool Needed(string entryName)
    {
        var name = Path.GetFileName(entryName.Replace('\\', '/'));
        if (name.Length == 0) return false;
        if (name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase)) return true;
        if (name is "llama-server" or "llama-server.exe") return true;
        bool lib = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dylib", StringComparison.Ordinal) || name.Contains(".so", StringComparison.Ordinal);
        if (!lib) return false;
        if (name.Contains("-impl", StringComparison.Ordinal)) return name.Contains("llama-server-impl", StringComparison.Ordinal);
        return true;
    }

    /// <summary>
    /// Unpacks the runtime archive into its versioned folder (via a temporary folder, renamed at the end). Every
    /// file llama-server needs (the exe and all its DLLs) lands flat next to the exe, is checked against the archive's
    /// size, loses any Mark-of-the-Web, and the exe's processor type is checked. Deleting and renaming retry with
    /// backoff because an antivirus often holds freshly written files for a few seconds.
    /// </summary>
    public static void ExtractRuntime(string archive, string targetDir)
    {
        var tmp = targetDir + ".tmp";
        if (Directory.Exists(tmp)) WithRetry(() => Directory.Delete(tmp, true));
        Directory.CreateDirectory(tmp);
        var root = Path.GetFullPath(tmp) + Path.DirectorySeparatorChar;
        var expected = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        string Dest(string entry)
        {
            // Flatten: the macOS/Linux archives have a llama-bXXXX/ folder, the Windows zip doesn't.
            var p = Path.GetFullPath(Path.Combine(tmp, Path.GetFileName(entry.Replace('\\', '/'))));
            if (!p.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("Unsafe path in archive: " + entry);
            return p;
        }
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(archive);
            foreach (var e in zip.Entries)
                if (e.Length > 0 && Needed(e.FullName))
                {
                    var dest = Dest(e.FullName);
                    e.ExtractToFile(dest, overwrite: true);
                    expected[Path.GetFileName(dest)] = e.Length;
                }
        }
        else
        {
            using var fs = File.OpenRead(archive);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            var links = new List<(string Path, string Target)>();
            while (tar.GetNextEntry() is { } e)
            {
                if (!Needed(e.Name)) continue;
                var dest = Dest(e.Name);
                if (e.EntryType is TarEntryType.SymbolicLink)
                {
                    var target = Path.GetFileName(e.LinkName);
                    if (target.Contains('/') || target.Contains("..")) continue;
                    links.Add((dest, target));
                }
                else if (e.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                {
                    e.ExtractToFile(dest, overwrite: true);
                    expected[Path.GetFileName(dest)] = e.Length;
                    if (!OperatingSystem.IsWindows() && (Path.GetFileName(dest) == "llama-server" || dest.Contains(".dylib") || dest.Contains(".so")))
                        File.SetUnixFileMode(dest, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
            }
            foreach (var (path, target) in links)
                if (!File.Exists(path)) File.CreateSymbolicLink(path, target);
        }
        if (VerifyUnpacked(tmp, expected) is { } problem) throw new InvalidDataException("The AI engine didn't unpack completely: " + problem);
        if (OperatingSystem.IsWindows()) foreach (var f in Directory.EnumerateFiles(tmp)) Unblock(f);
        File.WriteAllText(Path.Combine(tmp, ".complete"), LlamaBuild);
        if (Directory.Exists(targetDir)) WithRetry(() => Directory.Delete(targetDir, true));
        WithRetry(() => Directory.Move(tmp, targetDir));
    }

    /// <summary>Unpacks <paramref name="archive"/> (the pinned <paramref name="runtime"/>) into its folder and checks the server is built for this processor.</summary>
    public static void InstallRuntime(string archive, AIAsset runtime, string dataDir)
    {
        var dir = RuntimeDir(dataDir, runtime);
        ExtractRuntime(archive, dir);
        if (ExpectedMachine(runtime) is ushort want && OperatingSystem.IsWindows()
            && WrongMachine(Directory.GetFiles(dir).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)), want, PeMachine) is { } bad)
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
            throw new InvalidDataException($"{Path.GetFileName(bad.File)} in {runtime.Name} is built for another processor (0x{bad.Machine:X4}, expected 0x{want:X4})");
        }
    }

    /// <summary>
    /// Checks an unpacked folder: every file the archive had (name → size) is there with its size, and the server
    /// executable is among them. Null when fine, else what's wrong.
    /// </summary>
    public static string? VerifyUnpacked(string dir, IReadOnlyDictionary<string, long> expected)
    {
        if (!expected.Keys.Any(k => k is "llama-server" or "llama-server.exe")) return "llama-server isn't in the archive";
        foreach (var (name, size) in expected)
        {
            var f = new FileInfo(Path.Combine(dir, name));
            if (!f.Exists) return name + " is missing";
            if (f.Length != size) return $"{name} has {f.Length:N0} of {size:N0} bytes";
        }
        return null;
    }

    /// <summary>Removes the Mark-of-the-Web (the Zone.Identifier stream) that makes SmartScreen/Windows block a file. Windows only; harmless when absent.</summary>
    public static void Unblock(string file)
    {
        try { if (OperatingSystem.IsWindows()) File.Delete(file + ":Zone.Identifier"); }
        catch (Exception) { /* no stream, or a file system without streams */ }
    }

    /// <summary>Runs <paramref name="action"/>, retrying IO/permission failures with backoff (0.5, 1, 2, 4 s): an antivirus may hold new files briefly.</summary>
    public static void WithRetry(Action action, int attempts = 5)
    {
        for (int i = 1; ; i++)
        {
            try { action(); return; }
            catch (Exception ex) when (i < attempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(TimeSpan.FromMilliseconds(500 * Math.Pow(2, i - 1)));
            }
        }
    }

    /// <summary>The PE machine type of a Windows executable (0x8664 x64, 0xAA64 ARM64, 0x14C x86), or null when it isn't one.</summary>
    public static ushort? PeMachine(ReadOnlySpan<byte> head)
    {
        if (head.Length < 0x40 || head[0] != 'M' || head[1] != 'Z') return null;
        int pe = BitConverter.ToInt32(head.Slice(0x3C, 4));
        if (pe < 0 || pe + 6 > head.Length) return null;
        if (head[pe] != 'P' || head[pe + 1] != 'E' || head[pe + 2] != 0 || head[pe + 3] != 0) return null;
        return BitConverter.ToUInt16(head.Slice(pe + 4, 2));
    }

    public static ushort? PeMachine(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[4096];
            int n = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            return PeMachine(buf.AsSpan(0, n));
        }
        catch (Exception) { return null; }
    }

    /// <summary>The first exe/DLL whose PE machine type isn't <paramref name="want"/> (files that aren't PE are skipped), or null.</summary>
    public static (string File, ushort Machine)? WrongMachine(IEnumerable<string> files, ushort want, Func<string, ushort?> machine)
    {
        foreach (var f in files)
            if (machine(f) is ushort got && got != want) return (f, got);
        return null;
    }

    /// <summary>The PE machine type a Windows runtime archive's binaries must have (from its name), or null for other OSes.</summary>
    public static ushort? ExpectedMachine(AIAsset runtime) =>
        !runtime.Name.Contains("-win-", StringComparison.Ordinal) ? null
        : runtime.Name.Contains("arm64", StringComparison.Ordinal) ? (ushort)0xAA64
        : runtime.Name.Contains("x64", StringComparison.Ordinal) ? (ushort)0x8664 : null;

    /// <summary>The pinned runtime unpacked into the folder holding <paramref name="serverExe"/> (null when it's none of ours).</summary>
    public static AIAsset? RuntimeOf(string dataDir, string serverExe)
    {
        var dir = Path.GetFullPath(Path.GetDirectoryName(serverExe)!).TrimEnd(Path.DirectorySeparatorChar);
        foreach (var rt in Runtimes.Values)
            if (string.Equals(Path.GetFullPath(RuntimeDir(dataDir, rt)).TrimEnd(Path.DirectorySeparatorChar), dir,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return rt;
        return null;
    }
}
