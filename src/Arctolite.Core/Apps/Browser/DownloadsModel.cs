using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Apps.Browser;

/// <summary>Where a download stands. Saved as a number in downloads.json: only append.</summary>
public enum DownloadState { Downloading, Paused, Done, Failed, Cancelled, Blocked }

/// <summary>What the engine (WebView2) says a download is doing, without its types (so the rules here are testable).</summary>
public enum EngineDownloadState { InProgress, Interrupted, Completed }

/// <summary>
/// One download in Arctolite Browser's list (what is kept in downloads.json). The UI's item derives from it and adds
/// the engine's handle. JSON names are on users' disks: add, never rename. (No WPF here: unit-tested.)
/// </summary>
public class DownloadRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Url { get; set; } = "";
    public long Total { get; set; }
    public long Received { get; set; }
    public DownloadState State { get; set; }
    public DateTime When { get; set; } = DateTime.Now;
    /// <summary>3.20: the engine's interrupt reason ("NetworkFailed", "FileMalicious"…), "" when none.</summary>
    public string Reason { get; set; } = "";
    /// <summary>3.20: the type the server sent ("application/pdf"), "" when unknown.</summary>
    public string Mime { get; set; } = "";
    /// <summary>3.20: when it finished (Done), for "just now" cards and sorting; null otherwise.</summary>
    public DateTime? Finished { get; set; }
    /// <summary>3.20: the "this kind of file can harm your PC" note was answered with Keep (no more warning).</summary>
    public bool Kept { get; set; }
    /// <summary>From a private tab: never written to disk.</summary>
    [JsonIgnore] public bool Private { get; set; }
    /// <summary>0–1, or -1 when the size isn't known.</summary>
    [JsonIgnore] public double Progress => Total > 0 ? Math.Clamp((double)Received / Total, 0, 1) : -1;
    /// <summary>3.20.4: where a running download is in its last stretch (this session only).</summary>
    [JsonIgnore] public DownloadPhase Phase { get; set; }
    /// <summary>Still going (or paused, and can carry on).</summary>
    [JsonIgnore] public bool Running => State is DownloadState.Downloading or DownloadState.Paused;
}

/// <summary>
/// How a download's state moves, from what the user asks (pause, resume, cancel) and what the engine reports. Pausing
/// and cancelling both arrive from the engine as "interrupted": what the user asked for decides which it was.
/// </summary>
public static class DownloadMachine
{
    /// <summary>Bytes arrived. <paramref name="total"/> is null/0 when the server didn't say.</summary>
    public static void Progress(DownloadRecord d, long received, long? total)
    {
        if (received >= 0) d.Received = received;
        if (total is > 0) d.Total = total.Value;
    }

    /// <summary>True when the engine should be told to pause.</summary>
    public static bool Pause(DownloadRecord d)
    {
        if (d.State != DownloadState.Downloading) return false;
        d.State = DownloadState.Paused;
        return true;
    }

    /// <summary>True when the engine should be told to resume.</summary>
    public static bool Resume(DownloadRecord d)
    {
        if (d.State != DownloadState.Paused) return false;
        d.State = DownloadState.Downloading;
        d.Reason = "";
        return true;
    }

    /// <summary>True when there was something to cancel.</summary>
    public static bool Cancel(DownloadRecord d)
    {
        if (!d.Running) return false;
        d.State = DownloadState.Cancelled;
        return true;
    }

    /// <summary>
    /// The engine's state changed. Returns true while the engine's handle is still useful (running or resumable).
    /// <paramref name="reason"/> is the engine's interrupt reason name; <paramref name="resultPath"/> where it was saved.
    /// </summary>
    public static bool Engine(DownloadRecord d, EngineDownloadState state, bool canResume, string? reason, string? resultPath, DateTime now)
    {
        reason ??= "";
        switch (state)
        {
            case EngineDownloadState.Completed:
                d.State = DownloadState.Done;
                if (d.Total <= 0 || d.Received > d.Total) d.Total = d.Received;
                if (!string.IsNullOrEmpty(resultPath)) { d.FilePath = resultPath; d.Name = Path.GetFileName(resultPath); }
                d.Reason = "";
                d.Finished = now;
                return false;
            case EngineDownloadState.InProgress:
                if (d.State is DownloadState.Cancelled or DownloadState.Done or DownloadState.Blocked) return false;
                d.State = DownloadState.Downloading;
                return true;
            default:
                if (d.State == DownloadState.Cancelled) return false;
                if (d.State == DownloadState.Paused && (reason.Length == 0 || reason == "UserPaused")) return true;
                d.Reason = reason == "None" ? "" : reason;
                if (reason == "UserCanceled") { d.State = DownloadState.Cancelled; return false; }
                if (IsDanger(reason)) { d.State = DownloadState.Blocked; return false; }
                d.State = canResume ? DownloadState.Paused : DownloadState.Failed;
                return canResume;
        }
    }

    /// <summary>Blocked for safety (SmartScreen, antivirus, policy): never retried or opened by us.</summary>
    public static bool IsDanger(string? reason) => reason is "FileMalicious" or "FileSecurityCheckFailed" or "FileBlockedByPolicy" or "FileVirusInfected";

    /// <summary>Can be downloaded again from its address (not when it was blocked for safety).</summary>
    public static bool CanRetry(DownloadRecord d) =>
        d.State is DownloadState.Failed or DownloadState.Cancelled && d.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    /// <summary>The engine's interrupt reason in plain words.</summary>
    public static string ReasonText(string? reason) => reason switch
    {
        null or "" or "None" => "",
        "FileMalicious" => "Blocked: Windows security (SmartScreen) says this file is dangerous",
        "FileSecurityCheckFailed" => "Blocked: the security check couldn't vouch for this file",
        "FileBlockedByPolicy" => "Blocked by your organisation's or Windows' policy",
        "FileVirusInfected" => "Blocked: a virus was found",
        "FileAccessDenied" => "Couldn't save: no permission to write to that folder",
        "FileNoSpace" => "Couldn't save: the disk is full",
        "FileNameTooLong" => "Couldn't save: the file name is too long",
        "FileTooLarge" => "Couldn't save: the file is too large for this drive",
        "FileTooShort" or "FileHashMismatch" or "FileFailed" or "FileTransientError" => "Couldn't save the file",
        "NetworkFailed" or "NetworkDisconnected" => "Network error: the connection dropped",
        "NetworkTimeout" => "Network error: it timed out",
        "NetworkServerDown" => "The server isn't answering",
        "NetworkInvalidRequest" => "The request was refused",
        "ServerUnauthorized" or "ServerForbidden" => "The site refused: you may need to sign in",
        "ServerBadContent" => "The site doesn't have that file any more",
        "ServerCertificateProblem" => "The site's certificate isn't valid",
        "ServerNoRange" or "ServerContentLengthMismatch" or "ServerFailed" or "ServerUnexpectedResponse" or "ServerCrossOriginRedirect" => "The server had a problem",
        "UserCanceled" => "Cancelled",
        "UserShutdown" => "Stopped when Arctolite closed",
        "UserPaused" => "Paused",
        "DownloadProcessCrashed" => "The download stopped unexpectedly",
        _ => "Didn't finish",
    };
}

/// <summary>3.20.4: a running download is getting bytes, has them all and is being finished, or has gone quiet.</summary>
public enum DownloadPhase { Moving, Finishing, Stalled }

/// <summary>
/// 3.20.4: the downloads watchdog's rules. Every second while something downloads, Arctolite asks the engine itself
/// (not only its events, which can be lost: a tab unloaded mid-download never reported the end) how far each download
/// is and whether it has ended.
/// </summary>
public static class DownloadWatch
{
    /// <summary>Seconds with every byte in and no "completed" yet before the row says it's being finished.</summary>
    public const double FinishingAfter = 3;
    /// <summary>Seconds without a new byte (and not all in) before it counts as stalled.</summary>
    public const double StalledAfter = 20;
    /// <summary>Seconds a finished-looking download may sit before the log says what the engine and the disk show.</summary>
    public const double ReportAfter = 20;
    /// <summary>Seconds with every byte in, the file complete under its final name and the engine silent before Arctolite calls it done.</summary>
    public const double TrustFileAfter = 15;

    public static DownloadPhase Phase(long received, long total, double quietSeconds)
    {
        bool allIn = total > 0 && received >= total;
        if (allIn) return quietSeconds >= FinishingAfter ? DownloadPhase.Finishing : DownloadPhase.Moving;
        return quietSeconds >= StalledAfter ? DownloadPhase.Stalled : DownloadPhase.Moving;
    }

    /// <summary>
    /// True when the download is plainly finished although the engine never said so: every byte arrived, the file is on
    /// disk under its final name at its full size (the engine renames it there only at the very end), no temporary
    /// .crdownload of it is left, and nothing has moved for <see cref="TrustFileAfter"/> s.
    /// </summary>
    public static bool FileIsComplete(long received, long total, long? finalFileLength, bool partialFileLeft, double quietSeconds) =>
        total > 0 && received >= total && finalFileLength == total && !partialFileLeft && quietSeconds >= TrustFileAfter;
}

/// <summary>
/// Speed and time left, from the bytes received over time: a smoothed rate (so the numbers don't jump about), reset
/// when a download pauses. Timestamps are passed in, so it's testable.
/// </summary>
public sealed class DownloadRate
{
    long _lastBytes;
    DateTime _lastTime;
    bool _started, _known;
    double _bps;

    /// <summary>Smoothed bytes per second (0 until two samples are far enough apart).</summary>
    public double BytesPerSecond => _known ? _bps : 0;

    public void Add(long bytes, DateTime now)
    {
        if (!_started) { _started = true; _lastBytes = bytes; _lastTime = now; return; }
        double dt = (now - _lastTime).TotalSeconds;
        if (dt < 0) { _lastTime = now; _lastBytes = bytes; return; }
        if (dt < 0.5) return; // too close together to measure
        double inst = Math.Max(0, (bytes - _lastBytes) / dt);
        _bps = _known ? _bps * 0.7 + inst * 0.3 : inst;
        _known = true;
        _lastBytes = bytes;
        _lastTime = now;
    }

    /// <summary>Paused or resumed: measure afresh.</summary>
    public void Reset() { _started = false; _known = false; _bps = 0; }

    /// <summary>Time left, or null when it can't be told (size unknown, no speed yet, stalled).</summary>
    public TimeSpan? TimeLeft(long received, long total)
    {
        if (total <= 0 || !_known || _bps < 1) return null;
        long left = Math.Max(0, total - received);
        double s = left / _bps;
        if (s > TimeSpan.FromDays(7).TotalSeconds) return null;
        return TimeSpan.FromSeconds(Math.Ceiling(s));
    }
}

/// <summary>Words and numbers for downloads ("1.2 MB/s", "3 min left").</summary>
public static class DownloadText
{
    static readonly CultureInfo C = CultureInfo.CurrentCulture;

    public static string Size(long bytes)
    {
        string[] u = { "bytes", "KB", "MB", "GB", "TB" };
        double v = Math.Max(0, bytes);
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{Math.Max(0, bytes)} bytes" : v.ToString("0.#", C) + " " + u[i];
    }

    public static string Speed(double bytesPerSecond) => bytesPerSecond < 1 ? "" : Size((long)bytesPerSecond) + "/s";

    public static string TimeLeft(TimeSpan t)
    {
        if (t.TotalSeconds < 60) return $"{Math.Max(1, (int)Math.Ceiling(t.TotalSeconds))} s left";
        if (t.TotalMinutes < 60) return $"{(int)Math.Ceiling(t.TotalMinutes)} min left";
        int h = (int)t.TotalHours, m = t.Minutes;
        return m == 0 ? $"{h} h left" : $"{h} h {m} min left";
    }

    /// <summary>The line under a download's name in the list.</summary>
    public static string Status(DownloadRecord d, double bytesPerSecond, TimeSpan? left, DateTime now) => d.State switch
    {
        DownloadState.Downloading when d.Phase == DownloadPhase.Finishing =>
            $"{Size(d.Total)}  ·  Finishing: Windows is checking the file",
        DownloadState.Downloading when d.Phase == DownloadPhase.Stalled =>
            (d.Total > 0 ? $"{Size(d.Received)} of {Size(d.Total)}" : Size(d.Received)) + "  ·  Waiting for the site",
        DownloadState.Downloading => string.Join("  ·  ", new[]
        {
            d.Total > 0 ? $"{Size(d.Received)} of {Size(d.Total)}" : Size(d.Received),
            Speed(bytesPerSecond),
            left is { } l ? TimeLeft(l) : "",
        }.Where(s => s.Length > 0)),
        DownloadState.Paused => "Paused  ·  " + (d.Total > 0 ? $"{Size(d.Received)} of {Size(d.Total)}" : Size(d.Received))
            + (d.Reason.Length > 0 && d.Reason != "UserPaused" ? "  ·  " + DownloadMachine.ReasonText(d.Reason) : ""),
        DownloadState.Done => Size(d.Total > 0 ? d.Total : d.Received) + "  ·  " + When(d.Finished ?? d.When, now),
        DownloadState.Cancelled => "Cancelled",
        DownloadState.Blocked => DownloadMachine.ReasonText(d.Reason),
        _ => d.Reason.Length > 0 ? DownloadMachine.ReasonText(d.Reason) : "Didn't finish",
    };

    /// <summary>"Just now", "5 min ago", "Yesterday", or the date.</summary>
    public static string When(DateTime t, DateTime now)
    {
        var ago = now - t;
        if (ago < TimeSpan.FromMinutes(1)) return "Just now";
        if (ago < TimeSpan.FromHours(1)) return $"{(int)ago.TotalMinutes} min ago";
        if (t.Date == now.Date) return t.ToString("t", C);
        if (t.Date == now.Date.AddDays(-1)) return "Yesterday";
        return t.ToString("d", C);
    }
}

/// <summary>
/// The saved list (downloads.json): newest first, capped, private downloads never written, and anything still running
/// when Arctolite closed comes back as "didn't finish".
/// </summary>
public static class DownloadHistory
{
    public const int Cap = 200;

    /// <summary>Reads the saved list (bad entries dropped, running ones marked as stopped). Never throws.</summary>
    public static List<T> Load<T>(string? json) where T : DownloadRecord
    {
        List<T>? list = null;
        try { if (!string.IsNullOrWhiteSpace(json)) list = JsonSerializer.Deserialize<List<T>>(json); } catch { }
        list ??= new();
        list.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Name));
        foreach (var i in list)
        {
            if (!Enum.IsDefined(i.State)) i.State = DownloadState.Failed;
            if (i.Running) { i.State = DownloadState.Failed; i.Reason = "UserShutdown"; }
            i.Reason ??= ""; i.Mime ??= ""; i.Url ??= ""; i.FilePath ??= "";
        }
        // Newest first, and no more than the cap.
        list = list.OrderByDescending(i => i.When).ToList();
        if (list.Count > Cap) list.RemoveRange(Cap, list.Count - Cap);
        return list;
    }

    /// <summary>What's written: the non-private ones, up to the cap.</summary>
    public static string Save<T>(IEnumerable<T> items) where T : DownloadRecord =>
        JsonSerializer.Serialize(items.Where(i => !i.Private).Take(Cap).ToList());

    /// <summary>Adds a new download at the top; over the cap, the oldest finished ones go (running ones stay).</summary>
    public static void Add<T>(List<T> items, T item) where T : DownloadRecord
    {
        items.Insert(0, item);
        for (int i = items.Count - 1; items.Count > Cap && i >= 0; i--)
            if (!items[i].Running) items.RemoveAt(i);
    }

    /// <summary>Search by name or address (case-insensitive); empty: everything.</summary>
    public static IEnumerable<T> Search<T>(IEnumerable<T> items, string? query) where T : DownloadRecord
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return items;
        return items.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Url.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Clear all: everything that isn't running.</summary>
    public static int ClearFinished<T>(List<T> items) where T : DownloadRecord => items.RemoveAll(i => !i.Running);

    /// <summary>Whether the bar's downloads button shows: something running, or something from the last day.</summary>
    public static bool ShowButton<T>(IEnumerable<T> items, DateTime now) where T : DownloadRecord =>
        items.Any(i => i.Running || now - (i.Finished ?? i.When) < TimeSpan.FromHours(24));

    /// <summary>Overall progress of what's running (0–1), or -1 when nothing is.</summary>
    public static double RunningProgress<T>(IEnumerable<T> items) where T : DownloadRecord
    {
        var run = items.Where(i => i.Running).ToList();
        if (run.Count == 0) return -1;
        long total = run.Sum(i => Math.Max(0, i.Total)), got = run.Sum(i => i.Received);
        return total > 0 ? Math.Clamp((double)got / total, 0, 1) : 0;
    }
}

/// <summary>What happens when a download finishes: the card, a notification, opening by itself, which app opens it.</summary>
public static class DownloadOpenRules
{
    /// <summary>Files that run code: never opened by themselves, never "always open", and a warning on the card.</summary>
    static readonly HashSet<string> Executable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller", ".bat", ".cmd", ".com", ".scr", ".pif",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".ps1", ".psm1", ".psd1", ".ps1xml", ".hta", ".cpl", ".msc", ".jar", ".reg", ".lnk",
        ".url", ".inf", ".dll", ".sys", ".scf", ".application", ".gadget", ".msp", ".mst", ".vb", ".ws", ".xll", ".iso", ".img", ".vhd", ".vhdx",
        ".docm", ".xlsm", ".pptm", ".chm", ".py", ".pyw", ".sh",
    };

    /// <summary>".pdf" from "Report.PDF"; "" when there's none.</summary>
    public static string Extension(string? name)
    {
        var e = Path.GetExtension(name ?? "");
        return e.Length > 1 ? e.ToLowerInvariant() : "";
    }

    public static bool IsExecutable(string? name) => Executable.Contains(Extension(name));

    /// <summary>Tidies an "always open" entry the user typed ("PDF", "*.pdf", ".pdf" → ".pdf"); null when it isn't allowed.</summary>
    public static string? NormalizeType(string? typed)
    {
        var t = (typed ?? "").Trim().TrimStart('*').Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        if (t[0] != '.') t = "." + t;
        if (t.Length < 2 || t.Length > 16 || t.Skip(1).Any(c => !char.IsLetterOrDigit(c) && c != '_' && c != '-')) return null;
        return Executable.Contains(t) ? null : t;
    }

    /// <summary>The "always open" list cleaned: valid, no executables, no repeats, at most 50.</summary>
    public static List<string> Clean(IEnumerable<string>? types) =>
        (types ?? Array.Empty<string>()).Select(NormalizeType).Where(t => t is not null).Select(t => t!).Distinct().Take(50).ToList();

    /// <summary>"Always open files of this type" is offered for it.</summary>
    public static bool CanAlwaysOpen(string? name) => Extension(name) is { Length: > 0 } e && !Executable.Contains(e);

    /// <summary>Opens by itself when it finishes: its type is on the list, it isn't a program, it isn't blocked.</summary>
    public static bool ShouldAutoOpen(DownloadRecord d, IEnumerable<string>? alwaysOpen)
    {
        if (d.State != DownloadState.Done || IsExecutable(d.Name)) return false;
        var e = Extension(d.Name);
        return e.Length > 0 && (alwaysOpen ?? Array.Empty<string>()).Any(t => string.Equals(t, e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The card shows when a download finishes (setting on) and it wasn't opened by itself.</summary>
    public static bool ShowCard(bool cardSetting, bool autoOpened) => cardSetting && !autoOpened;

    /// <summary>A notification too, when the browser isn't in front (or is minimized) and it's done or blocked.</summary>
    public static bool Notify(DownloadRecord d, bool browserInFront) =>
        !browserInFront && d.State is DownloadState.Done or DownloadState.Blocked or DownloadState.Failed;

    /// <summary>"reader" when PDFs open in Arctolite Reader (setting on), else null (Windows' default app).</summary>
    public static string? OwnApp(string? name, bool pdfInReader) => pdfInReader && Extension(name) == ".pdf" ? "reader" : null;
}
