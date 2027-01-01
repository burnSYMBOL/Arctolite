using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Arctolite.Core.Apps.AI;

/// <summary>What a Python run gave: its output, any pictures it saved, and how it ended.</summary>
public sealed record PythonRunResult(string Output, string Errors, int ExitCode, bool TimedOut, IReadOnlyList<string> Images, TimeSpan Took, bool Truncated)
{
    public bool Ok => ExitCode == 0 && !TimedOut;
}

/// <summary>
/// Code mode's "Run" for Python: the official Windows embeddable package from python.org (pinned version, size and
/// SHA-256; downloaded only when the user agrees), run as a separate process for each snippet:
/// <list type="bullet">
/// <item>always after the user confirms (the UI asks every time);</item>
/// <item>a fresh empty temporary working folder, deleted afterwards (pictures it saved are copied out first);</item>
/// <item>a time limit (the process tree is killed);</item>
/// <item>isolated mode (-I: no user site-packages, no PYTHON* variables), a cleared environment (no proxies or
/// tokens), and — best effort, not a security boundary — the socket module made to refuse connections so the
/// snippet can't reach the network by accident;</item>
/// <item>output capped.</item>
/// </list>
/// It's still a program running as the user, so the confirmation says so.
/// </summary>
public static class PythonSandbox
{
    public const string Version = "3.12.10";

    /// <summary>Pinned embeddable packages (sizes and SHA-256 measured from python.org; python.org's published MD5 matched).</summary>
    public static readonly AIAsset X64 = new("python-3.12.10-embed-amd64.zip", "https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip",
        11_133_606, "4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3", "python");
    public static readonly AIAsset Arm64 = new("python-3.12.10-embed-arm64.zip", "https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-arm64.zip",
        10_413_299, "3065efc3d382d1cda66757ac71ade11904fa6e350f5a97eb74811acd71ba5532", "python");

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    /// <summary>Most characters of output kept (each of stdout and stderr).</summary>
    public const int MaxOutput = 64_000;
    /// <summary>Longest snippet run.</summary>
    public const int MaxCode = 200_000;

    /// <summary>The package for this PC, or null (not Windows, or a processor python.org doesn't build for).</summary>
    public static AIAsset? PackageFor(Architecture arch, bool windows) => !windows ? null : arch switch
    {
        Architecture.X64 => X64,
        Architecture.Arm64 => Arm64,
        _ => null,
    };

    public static AIAsset? Package => PackageFor(RuntimeInformation.OSArchitecture, OperatingSystem.IsWindows());

    /// <summary>Where the package is unpacked (a folder per version).</summary>
    public static string InstallDir(string dataDir) => Path.Combine(dataDir, "python", "python-" + Version);

    public static string PythonExe(string dataDir) => Path.Combine(InstallDir(dataDir), "python.exe");

    public static bool IsInstalled(string dataDir) => File.Exists(PythonExe(dataDir));

    // ───────── macOS ─────────

    /// <summary>
    /// A Python 3 that's already on this Mac (python.org, Homebrew or Apple's command line tools), or null. Never
    /// /usr/bin/python3: without Apple's tools that one only opens a window asking to install them.
    /// </summary>
    public static string? MacPython() => new[]
    {
        "/Library/Frameworks/Python.framework/Versions/Current/bin/python3", "/opt/homebrew/bin/python3", "/usr/local/bin/python3",
        "/Library/Developer/CommandLineTools/usr/bin/python3", "/Applications/Xcode.app/Contents/Developer/usr/bin/python3",
    }.FirstOrDefault(File.Exists);

    /// <summary>
    /// What macOS itself enforces for a run (sandbox-exec): no network at all, nothing written outside the temporary
    /// folder, and nothing read from people's folders or other disks.
    /// </summary>
    static string MacFence(string work) =>
        "(version 1)(allow default)(deny network*)(deny file-write*)(deny file-read* (subpath \"/Users\") (subpath \"/Volumes\"))"
        + $"(allow file-write* (subpath \"{work}\") (literal \"/dev/null\") (literal \"/dev/stdout\") (literal \"/dev/stderr\") (literal \"/dev/dtracehelper\"))(allow file-read* (subpath \"{work}\"))(deny appleevent-send)";

    [DllImport("libc", EntryPoint = "realpath")] static extern IntPtr RealPath(string path, IntPtr buffer);
    static string Real(string path) { var p = RealPath(path, IntPtr.Zero); return p == IntPtr.Zero ? path : Marshal.PtrToStringUTF8(p) ?? path; }

    /// <summary>"python", "py", "python3", "ipython" (any case, with or without "{.python}") are Python fences.</summary>
    public static bool IsPython(string? fenceInfo)
    {
        var lang = (fenceInfo ?? "").Trim().Trim('{', '}').TrimStart('.').Split(' ', ',')[0].ToLowerInvariant();
        return lang is "python" or "py" or "python3" or "py3" or "ipython" or "pycon";
    }

    /// <summary>Downloads (verified) and unpacks the package into <see cref="InstallDir"/>, atomically. The caller has the user's consent.</summary>
    public static async Task InstallAsync(HttpClient http, string dataDir, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var asset = Package ?? throw new PlatformNotSupportedException("Python can only be set up on Windows (x64 or ARM64).");
        var zip = Path.Combine(dataDir, "python", asset.Name);
        await AIDownloads.DownloadAsync(http, asset, zip, progress, "Python " + Version, ct).ConfigureAwait(false);
        var target = InstallDir(dataDir);
        var tmp = target + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        await Task.Run(() =>
        {
            ZipFile.ExtractToDirectory(zip, tmp);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(tmp, target);
            try { File.Delete(zip); } catch (IOException) { }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The script actually run: blocks the network (best effort), makes matplotlib (when present) draw to files,
    /// then runs the user's code from <c>snippet.py</c> as <c>__main__</c> so tracebacks show its own line numbers.
    /// </summary>
    public static string Runner(bool allowNetwork) => (allowNetwork ? "" : """
        import socket as _s
        def _blocked(*a, **k):
            raise OSError("Network access is turned off for code run by Arctolite AI")
        class _NoNet(_s.socket):
            def connect(self, *a, **k): _blocked()
            def connect_ex(self, *a, **k): _blocked()
            def sendto(self, *a, **k): _blocked()
        _s.socket = _NoNet
        _s.create_connection = _blocked
        _s.getaddrinfo = _blocked
        _s.gethostbyname = _blocked
        del _s

        """) + """
        import os as _os, sys as _sys, runpy as _runpy
        _os.environ["MPLBACKEND"] = "Agg"
        try:
            import matplotlib.pyplot as _plt
            _show = _plt.show
            _n = [0]
            def _save_show(*a, **k):
                for _f in _plt.get_fignums():
                    _n[0] += 1
                    _plt.figure(_f).savefig("plot-%d.png" % _n[0], dpi=110, bbox_inches="tight")
                _plt.close("all")
            _plt.show = _save_show
        except Exception:
            _plt = None
        _sys.argv = ["snippet.py"]
        try:
            _runpy.run_path("snippet.py", run_name="__main__")
        finally:
            if _plt is not None:
                try: _plt.show()
                except Exception: pass
        """;

    /// <summary>The environment the process gets: only what Windows needs to start a program, plus UTF-8 output.</summary>
    public static Dictionary<string, string> Environment(string workDir)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var keep in new[] { "SystemRoot", "SYSTEMROOT", "windir", "SystemDrive", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS", "PATHEXT" })
            if (System.Environment.GetEnvironmentVariable(keep) is { } v) env[keep] = v;
        env["TEMP"] = env["TMP"] = env["HOME"] = env["USERPROFILE"] = workDir;
        env["PYTHONIOENCODING"] = "utf-8";
        env["PYTHONUTF8"] = "1";
        env["PYTHONDONTWRITEBYTECODE"] = "1";
        env["MPLBACKEND"] = "Agg";
        return env;
    }

    /// <summary>Keeps the first part of a long output with a note of what was cut.</summary>
    public static string Cap(string s, int max, out bool cut)
    {
        cut = s.Length > max;
        return cut ? s[..max] + $"\n… (output cut: {s.Length - max:N0} more characters)" : s;
    }

    /// <summary>
    /// Runs <paramref name="code"/> with <paramref name="python"/> (python.exe of the package, or any interpreter for
    /// tests) in a new temporary folder. Pictures the code saved (PNG, JPEG, SVG, GIF) are copied to
    /// <paramref name="keepImagesIn"/> and listed. <paramref name="fenced"/> (macOS only): inside macOS' own sandbox. Never throws for the code's own errors.
    /// </summary>
    public static async Task<PythonRunResult> RunAsync(string python, string code, string keepImagesIn, TimeSpan? timeout = null, bool allowNetwork = false, CancellationToken ct = default, bool fenced = false)
    {
        if (code.Length > MaxCode) throw new ArgumentException($"The code is too long to run (the limit is {MaxCode:N0} characters).");
        var work = Path.Combine(Path.GetTempPath(), "arctolite-python-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(work);
        var sw = Stopwatch.StartNew();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(work, "snippet.py"), code, new UTF8Encoding(false), ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(work, "_arctolite_run.py"), Runner(allowNetwork), new UTF8Encoding(false), ct).ConfigureAwait(false);
            var psi = new ProcessStartInfo(python)
            {
                WorkingDirectory = work, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            if (fenced && OperatingSystem.IsMacOS())
            {
                psi.FileName = "/usr/bin/sandbox-exec";
                foreach (var a in new[] { "-p", MacFence(Real(work)), python }) psi.ArgumentList.Add(a);
            }
            foreach (var a in new[] { "-I", "-X", "utf8", "-B", "_arctolite_run.py" }) psi.ArgumentList.Add(a);
            psi.Environment.Clear();
            foreach (var (k, v) in Environment(work)) psi.Environment[k] = v;
            // Not Windows (tests on a Mac): the interpreter needs PATH to find itself when given by name.
            if (!OperatingSystem.IsWindows() && System.Environment.GetEnvironmentVariable("PATH") is { } path) psi.Environment["PATH"] = path;

            using var p = new Process { StartInfo = psi };
            var outText = new StringBuilder();
            var errText = new StringBuilder();
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (outText) if (outText.Length <= MaxOutput) outText.Append(e.Data).Append('\n'); };
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (errText) if (errText.Length <= MaxOutput) errText.Append(e.Data).Append('\n'); };
            p.Start();
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            p.StandardInput.Close(); // input() gets end-of-file instead of waiting forever
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            bool timedOut = false;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(timeout ?? DefaultTimeout);
                try { await p.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    timedOut = !ct.IsCancellationRequested;
                    try { p.Kill(entireProcessTree: true); } catch (Exception) { }
                    try { await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch (Exception) { }
                    ct.ThrowIfCancellationRequested();
                }
            }
            try { p.WaitForExit(2000); } catch (Exception) { } // flushes the async readers
            sw.Stop();
            var images = new List<string>();
            Directory.CreateDirectory(keepImagesIn);
            foreach (var f in Directory.EnumerateFiles(work, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
            {
                if (images.Count >= 8) break;
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp") || new FileInfo(f).Length > 20L * 1024 * 1024) continue;
                var dest = Path.Combine(keepImagesIn, Guid.NewGuid().ToString("N")[..10] + "-" + Path.GetFileName(f));
                File.Copy(f, dest);
                images.Add(dest);
            }
            string o, e;
            lock (outText) o = Cap(outText.ToString(), MaxOutput, out var c1);
            lock (errText) e = Cap(ScrubRunner(errText.ToString()), MaxOutput, out var c2);
            return new PythonRunResult(o.TrimEnd('\n'), e.TrimEnd('\n'), timedOut ? -1 : p.ExitCode, timedOut, images, sw.Elapsed, o.Length >= MaxOutput || e.Length >= MaxOutput);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    /// <summary>Drops the runner's own frames from a traceback so it points at the user's code.</summary>
    public static string ScrubRunner(string stderr)
    {
        if (!stderr.Contains("_arctolite_run.py")) return stderr;
        var lines = stderr.Replace("\r\n", "\n").Split('\n').ToList();
        var keep = new List<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            bool frame = l.TrimStart().StartsWith("File \"", StringComparison.Ordinal);
            if (frame && (l.Contains("_arctolite_run.py") || l.Contains("runpy.py") || l.Contains("<frozen runpy>")))
            {
                // Skip the frame line and its source/caret lines.
                while (i + 1 < lines.Count && !lines[i + 1].TrimStart().StartsWith("File \"", StringComparison.Ordinal) && lines[i + 1].StartsWith("    ", StringComparison.Ordinal)) i++;
                continue;
            }
            keep.Add(l);
        }
        return string.Join("\n", keep);
    }
}
