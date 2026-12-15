using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.Core.Apps.Browser;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.Services.Browser;

/// <summary>One download in Arctolite Browser's list: the saved record plus, while it runs, the engine's handle.</summary>
public sealed class DownloadItem : DownloadRecord
{
    /// <summary>The engine's handle while it's running this session (pause, resume, cancel).</summary>
    [JsonIgnore] public CoreWebView2DownloadOperation? Operation { get; set; }
    /// <summary>Speed and time left (this session only).</summary>
    [JsonIgnore] public DownloadRate Rate { get; } = new();
    /// <summary>The browser window that started it (its downloads button gets the card).</summary>
    [JsonIgnore] public object? Owner { get; set; }
    /// <summary>3.20.4: the tab's engine that started it (its own downloads panel, for a download being finished).</summary>
    [JsonIgnore] public CoreWebView2? Core { get; set; }
    /// <summary>3.20.4: the last time a byte arrived (the watchdog's clock).</summary>
    [JsonIgnore] public DateTime LastProgress { get; set; } = DateTime.UtcNow;
    /// <summary>3.20.4: the watchdog already wrote what it saw for this one.</summary>
    [JsonIgnore] public bool Reported { get; set; }
}

/// <summary>
/// Arctolite Browser's downloads: every download this profile starts (the engine's own download bubble is hidden),
/// with progress, speed, pause and resume, and the last <see cref="DownloadHistory.Cap"/> kept between runs. The
/// rules (states, the saved list, time left) are in Core's <see cref="DownloadMachine"/> and <see cref="DownloadHistory"/>.
/// </summary>
public static class Downloads
{
    static string FilePath => Path.Combine(BrowserEngine.DataDir, "downloads.json");
    static List<DownloadItem>? _items;
    static readonly System.Windows.Threading.DispatcherTimer SaveTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    static readonly System.Windows.Threading.DispatcherTimer ChangedTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    static int _saveGen;

    /// <summary>Something in the list changed (raised at most four times a second, on the UI thread).</summary>
    public static event Action? Changed;
    /// <summary>An item was added or removed (the downloads sheet rebuilds its rows).</summary>
    public static event Action? ListChanged;
    /// <summary>3.20: a download finished, or stopped for good (done, blocked, failed), on the UI thread: the card and the notification.</summary>
    public static event Action<DownloadItem>? Ended;

    /// <summary>Newest first.</summary>
    public static List<DownloadItem> Items
    {
        get
        {
            if (_items is not null) return _items;
            string? json = null;
            try { if (File.Exists(FilePath)) json = File.ReadAllText(FilePath); }
            catch (Exception ex) { Log.Warn("Downloads list: " + ex.Message); }
            // Bad entries go; whatever was still running when the app closed can't carry on: it can be downloaded again.
            _items = DownloadHistory.Load<DownloadItem>(json);
            SaveTimer.Tick += (_, _) => { SaveTimer.Stop(); SaveInBackground(); };
            ChangedTimer.Tick += (_, _) => { ChangedTimer.Stop(); Changed?.Invoke(); };
            return _items;
        }
    }

    public static bool AnyRunning => Items.Any(i => i.State is DownloadState.Downloading);

    /// <summary>Overall progress of what's downloading (0–1), or -1 when nothing is (or no sizes are known).</summary>
    public static double RunningProgress => DownloadHistory.RunningProgress(Items);

    /// <summary>Starts following a download the engine began.</summary>
    public static DownloadItem Track(CoreWebView2DownloadOperation op, string path, bool isPrivate, object? owner = null, CoreWebView2? core = null)
    {
        var item = new DownloadItem
        {
            Name = Path.GetFileName(path), FilePath = path, Url = op.Uri ?? "", Total = (long)(op.TotalBytesToReceive ?? 0), Received = op.BytesReceived,
            State = DownloadState.Downloading, Operation = op, Private = isPrivate, Owner = owner, Core = core,
        };
        try { item.Mime = op.MimeType ?? ""; } catch { }
        DownloadHistory.Add(Items, item);
        Arctolite.Core.Power.Busy.Set(item, "browser download", true); // 3.19: no efficiency mode while it runs
        item.Rate.Add(item.Received, DateTime.UtcNow);
        op.BytesReceivedChanged += (_, _) => { try { Bytes(item, op); Poke(); } catch (Exception ex) { Log.Info("Download progress: " + ex.Message); } };
        op.StateChanged += (_, _) => Sync(item, op);
        ListChanged?.Invoke();
        Poke();
        SaveSoon();
        StartWatch();
        return item;
    }

    /// <summary>Reads how many bytes are in from the engine (true when that moved).</summary>
    static bool Bytes(DownloadItem item, CoreWebView2DownloadOperation op)
    {
        long before = item.Received, total = item.Total;
        DownloadMachine.Progress(item, op.BytesReceived, (long?)op.TotalBytesToReceive);
        if (item.Received == before && item.Total == total) return false;
        item.LastProgress = DateTime.UtcNow;
        item.Rate.Add(item.Received, DateTime.UtcNow);
        return true;
    }

    /// <summary>The engine's state changed (its event, or the watchdog noticed the event never came).</summary>
    static void Sync(DownloadItem item, CoreWebView2DownloadOperation op)
    {
        try
        {
            var before = item.State;
            string reason = "";
            try { reason = op.InterruptReason.ToString(); } catch { }
            var st = op.State switch
            {
                CoreWebView2DownloadState.Completed => EngineDownloadState.Completed,
                CoreWebView2DownloadState.Interrupted => EngineDownloadState.Interrupted,
                _ => EngineDownloadState.InProgress,
            };
            if (st == EngineDownloadState.Completed) { try { DownloadMachine.Progress(item, op.BytesReceived, (long?)op.TotalBytesToReceive); } catch { } }
            string? result = null;
            if (st == EngineDownloadState.Completed) { try { result = op.ResultFilePath; } catch { } }
            bool keep = DownloadMachine.Engine(item, st, SafeCanResume(op), reason, result, DateTime.Now);
            if (!keep) item.Operation = null;
            Changed_(item, before);
        }
        catch (Exception ex) { Log.Warn("Download state: " + ex.Message); }
    }

    /// <summary>After a state change: speed, busy, the list, the card and the notification.</summary>
    static void Changed_(DownloadItem item, DownloadState before)
    {
        if (item.State != before) { item.Rate.Reset(); item.Phase = DownloadPhase.Moving; }
        try { Arctolite.Core.Power.Busy.Set(item, "browser download", item.State == DownloadState.Downloading); } catch (Exception ex) { Log.Info("Download busy: " + ex.Message); } // 3.19
        Poke();
        SaveSoon();
        if (item.State != before && item.State is DownloadState.Done or DownloadState.Blocked or DownloadState.Failed)
        {
            try { Ended?.Invoke(item); } catch (Exception ex) { Log.Warn("Download finished: " + ex.Message); }
        }
    }

    // ───────── 3.20.4: the watchdog ─────────

    static System.Windows.Threading.DispatcherTimer? _watch;

    static void StartWatch()
    {
        if (_watch is null)
        {
            _watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _watch.Tick += (_, _) => Watch();
        }
        if (!_watch.IsEnabled) _watch.Start();
    }

    /// <summary>
    /// Once a second while anything downloads: asks the engine directly how far each download is and whether it ended
    /// (its events can be lost), shows "Finishing" while Windows checks a complete file, writes what it sees to the log
    /// when one sits finished-looking for 20 s, and calls it done when the file is plainly complete on disk.
    /// </summary>
    static void Watch()
    {
        bool any = false;
        var now = DateTime.UtcNow;
        foreach (var item in Items.ToList())
        {
            if (item.State != DownloadState.Downloading || item.Operation is not { } op) continue;
            any = true;
            try
            {
                bool moved = Bytes(item, op);
                CoreWebView2DownloadState engine;
                try { engine = op.State; }
                catch (Exception ex)
                {
                    // The engine's handle is gone (its tab closed): only the disk can still tell.
                    if (!item.Reported) { item.Reported = true; Log.Note("Download: the engine let go of a running download (" + ex.GetType().Name + ")"); }
                    engine = CoreWebView2DownloadState.InProgress;
                }
                if (engine != CoreWebView2DownloadState.InProgress)
                {
                    Log.Note($"Download: the engine said {engine} without telling us; caught up");
                    Sync(item, op);
                    continue;
                }
                double quiet = (now - item.LastProgress).TotalSeconds;
                var phase = DownloadWatch.Phase(item.Received, item.Total, quiet);
                if (phase != item.Phase) { item.Phase = phase; Poke(); }
                else if (moved) Poke();
                if (phase == DownloadPhase.Moving) continue;

                var (finalLength, partialLeft) = OnDisk(item);
                if (!item.Reported && quiet >= DownloadWatch.ReportAfter)
                {
                    item.Reported = true;
                    Log.Note($"Download: no progress for {quiet:0} s; engine {engine}, {item.Received} of {item.Total} bytes, final file {(finalLength is { } l ? l + " bytes" : "not there")}, partial file {(partialLeft ? "there" : "gone")}");
                }
                if (DownloadWatch.FileIsComplete(item.Received, item.Total, finalLength, partialLeft, quiet))
                {
                    Log.Note("Download: the file is complete on disk but the engine never finished it; marked done");
                    var before = item.State;
                    // The handle stays: if the engine still reports something (blocked by antivirus), that wins.
                    DownloadMachine.Engine(item, EngineDownloadState.Completed, false, "", null, DateTime.Now);
                    Changed_(item, before);
                }
            }
            catch (Exception ex) { Log.Info("Download watch: " + ex.Message); }
        }
        if (!any) _watch?.Stop();
    }

    /// <summary>The final file's length (null when it isn't there yet) and whether a temporary .crdownload of it is left.</summary>
    static (long? finalLength, bool partialLeft) OnDisk(DownloadItem item)
    {
        long? final = null;
        bool partial = false;
        try
        {
            var f = new FileInfo(item.FilePath);
            if (f.Exists) final = f.Length;
            if (File.Exists(item.FilePath + ".crdownload")) partial = true;
            else if (f.Directory is { Exists: true } dir)
                // The engine's own temporary name ("Unconfirmed 123456.crdownload") at this download's size.
                foreach (var c in dir.EnumerateFiles("*.crdownload"))
                    if (c.Length == item.Total && (DateTime.UtcNow - c.LastWriteTimeUtc).TotalMinutes < 30) { partial = true; break; }
        }
        catch { }
        return (final, partial);
    }

    /// <summary>3.20.4: the engine's own downloads panel (where a check it's waiting on can be answered).</summary>
    public static bool OpenEnginePanel(DownloadItem item)
    {
        try { if (item.Core is { } c) { c.OpenDefaultDownloadDialog(); return true; } }
        catch (Exception ex) { Log.Info("Engine downloads panel: " + ex.Message); }
        return false;
    }

    static bool SafeCanResume(CoreWebView2DownloadOperation op) { try { return op.CanResume; } catch { return false; } }

    /// <summary>Whether a paused (or interrupted) download can carry on where it stopped.</summary>
    public static bool CanResume(DownloadItem i) => i.State == DownloadState.Paused && i.Operation is { } op && SafeCanResume(op);

    public static void Pause(DownloadItem i)
    {
        if (i.Operation is not { } op || !DownloadMachine.Pause(i)) return;
        try { op.Pause(); } catch (Exception ex) { Log.Info("Download pause: " + ex.Message); }
        i.Rate.Reset();
        Arctolite.Core.Power.Busy.Set(i, "browser download", false);
        Poke();
    }

    public static void Resume(DownloadItem i)
    {
        if (i.Operation is not { } op || !DownloadMachine.Resume(i)) return;
        i.LastProgress = DateTime.UtcNow; i.Phase = DownloadPhase.Moving; i.Reported = false; StartWatch();
        try { op.Resume(); Arctolite.Core.Power.Busy.Set(i, "browser download", true); }
        catch (Exception ex) { Log.Info("Download resume: " + ex.Message); i.State = DownloadState.Failed; i.Operation = null; }
        i.Rate.Reset();
        Poke();
    }

    public static void Cancel(DownloadItem i)
    {
        DownloadMachine.Cancel(i);
        try { i.Operation?.Cancel(); } catch (Exception ex) { Log.Info("Download cancel: " + ex.Message); }
        i.Operation = null;
        Arctolite.Core.Power.Busy.Set(i, "browser download", false);
        Poke();
        SaveSoon();
    }

    /// <summary>Takes it off the list (the file stays). A running download is cancelled first.</summary>
    public static void Remove(DownloadItem i)
    {
        if (i.Running) Cancel(i);
        Items.Remove(i);
        ListChanged?.Invoke();
        Poke();
        SaveSoon();
    }

    /// <summary>Clears everything that has finished (running downloads stay).</summary>
    public static void ClearFinished()
    {
        DownloadHistory.ClearFinished(Items);
        ListChanged?.Invoke();
        Poke();
        SaveSoon();
    }

    /// <summary>The "can harm your PC" note was answered Keep.</summary>
    public static void Keep(DownloadItem i) { i.Kept = true; Poke(); SaveSoon(); }

    /// <summary>The file goes to the Recycle Bin and the download leaves the list.</summary>
    public static async Task<bool> DeleteFileAsync(DownloadItem i, IntPtr owner)
    {
        bool ok = true;
        if (File.Exists(i.FilePath)) ok = await FileOps.RecycleAsync(new[] { i.FilePath }, owner);
        if (ok) Remove(i);
        return ok;
    }

    static void Poke() { if (!ChangedTimer.IsEnabled) ChangedTimer.Start(); }

    static void SaveSoon() { SaveTimer.Stop(); SaveTimer.Start(); }

    /// <summary>The list is written off the UI thread (the newest write wins).</summary>
    static void SaveInBackground()
    {
        if (_items is null) return;
        string json;
        try { json = DownloadHistory.Save(_items); } catch (Exception ex) { Log.Warn("Downloads list: " + ex.Message); return; }
        int gen = Interlocked.Increment(ref _saveGen);
        _ = Task.Run(() => { lock (SaveTimer) { if (gen == Volatile.Read(ref _saveGen)) Write(json); } });
    }

    public static void SaveNow()
    {
        if (_items is null) return;
        Interlocked.Increment(ref _saveGen);
        try { lock (SaveTimer) Write(DownloadHistory.Save(_items)); }
        catch (Exception ex) { Log.Warn("Downloads list: " + ex.Message); }
    }

    static void Write(string json)
    {
        try
        {
            Directory.CreateDirectory(BrowserEngine.DataDir);
            // Private tabs' downloads aren't remembered (DownloadHistory.Save leaves them out).
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Warn("Downloads list: " + ex.Message); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Your Downloads folder (wherever you moved it).</summary>
    public static string WindowsDownloads()
    {
        try
        {
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0)
            {
                try { var s = Marshal.PtrToStringUni(p); if (!string.IsNullOrEmpty(s)) return s; }
                finally { Marshal.FreeCoTaskMem(p); }
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>Where downloads go: the folder from Settings when it still exists, otherwise Downloads.</summary>
    public static string Folder(string chosen) => chosen.Length > 0 && Directory.Exists(chosen) ? chosen : WindowsDownloads();

    /// <summary>"12.3 MB of 40 MB  ·  2.1 MB/s  ·  3 min left" style lines.</summary>
    public static string Describe(DownloadItem i) =>
        DownloadText.Status(i, i.Rate.BytesPerSecond, i.Rate.TimeLeft(i.Received, i.Total), DateTime.Now);
}
