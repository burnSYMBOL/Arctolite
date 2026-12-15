using Arctolite.Core.Tutorial;

namespace Arctolite.Services;

/// <summary>
/// The "tutorial in progress" file: what Home looked like before the interactive tutorial, kept in the data folder
/// while the tour runs. Ended normally, Home is put back and the file deleted. If Arctolite closed or crashed mid-tour,
/// the next start puts Home back from it (<see cref="RestorePending"/>) before anything is drawn. Writes go one after
/// another on a background thread (never on the UI thread).
/// </summary>
public static class TutorialRecovery
{
    static string FilePath => Path.Combine(Storage.DataDir, TutorialSnapshot.FileName);
    static Task _io = Task.CompletedTask;
    static readonly object _gate = new();

    static void Queue(Action a)
    {
        lock (_gate) _io = _io.ContinueWith(_ => { try { a(); } catch (Exception ex) { Log.Warn("Tutorial snapshot file: " + ex.Message); } }, TaskScheduler.Default);
    }

    /// <summary>Writes the snapshot (atomically: a temporary file, then moved over).</summary>
    public static void Save(TutorialSnapshot snap)
    {
        var json = snap.ToJson();
        Queue(() =>
        {
            Directory.CreateDirectory(Storage.DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
        });
    }

    /// <summary>Deletes the file once Home was put back, after the restored files had time to be saved (they save shortly after).</summary>
    public static void Delete() => Queue(() =>
    {
        Thread.Sleep(2000);
        if (File.Exists(FilePath)) File.Delete(FilePath);
    });

    /// <summary>At exit: waits for pending writes, then deletes the file now (Home was already put back).</summary>
    public static void DeleteNow()
    {
        try { Task t; lock (_gate) t = _io; t.Wait(TimeSpan.FromSeconds(2)); } catch { }
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (Exception ex) { Log.Warn("Tutorial snapshot file: " + ex.Message); }
    }

    /// <summary>
    /// At start-up, right after loading (before the launcher exists): a tour that didn't end properly last time is put
    /// back now. A damaged file is set aside, never used.
    /// </summary>
    public static void RestorePending(DataService data)
    {
        try
        {
            var path = FilePath;
            if (!File.Exists(path)) return;
            var snap = TutorialSnapshot.Parse(File.ReadAllText(path));
            if (snap is null)
            {
                Log.Note("Tutorial: the in-progress snapshot was damaged; set aside, nothing restored");
                File.Move(path, path + ".damaged", overwrite: true);
                return;
            }
            if (!TutorialRestore.IsFromLastRun(snap, data.Settings))
            {
                Log.Note($"Tutorial: an old in-progress snapshot (taken {snap.TakenUtc:u}, another version ran since); set aside, nothing restored");
                File.Move(path, path + ".stale", overwrite: true);
                return;
            }
            // The file goes first: if it can't be removed, nothing is restored (or every start would roll Home back again).
            File.Delete(path);
            if (File.Exists(path)) { Log.Warn("Tutorial: the in-progress snapshot couldn't be removed; nothing restored"); return; }
            var plan = TutorialRestore.Plan(snap, data.Settings, data.Layout, data.User);
            if (plan.Any) { data.ReplaceForTutorial(plan.Settings, plan.Layout, plan.User); data.FlushAll(); } // (start-up: nothing is on screen yet)
            Log.Note($"Tutorial: the last tour didn't finish (started {snap.TakenUtc:u}); Home was put back as it was before it"
                + (plan.Any ? $" ({(plan.Settings is null ? "" : "settings ")}{(plan.Layout is null ? "" : "layout ")}{(plan.User is null ? "" : "icons and names")})" : " (nothing had changed)"));
        }
        catch (Exception ex) { Log.Error("Tutorial recovery", ex); }
    }
}
