using System.Globalization;
using Arctolite.Core.Apps.Reminders;

namespace Arctolite.Services;

/// <summary>
/// Reminders ticked off outside Arctolite Reminders (in Calendar). Only Reminders ever writes its own file; another app
/// leaves a note in the folder beside it, and Reminders carries the notes out: at once while it runs, otherwise when it
/// next opens. So both apps can be open and neither writes over the other.
/// </summary>
public static class ReminderTicks
{
    /// <param name="Due">The date it had when it was ticked: a repeating one that has moved on meanwhile isn't ticked twice.</param>
    public sealed record Tick(string File, string Id, bool Done, DateTime? Due, DateTime At);
    static string Home => Path.Combine(Storage.AppsRoot, "Reminders");
    static string Dir => Path.Combine(Home, "Ticks");
    public static string DataFile => Path.Combine(Home, "reminders.json");

    /// <summary>Leaves a note; its name takes it back as long as nobody has carried it out. Throws an IOException when it can't be written.</summary>
    public static string Leave(string id, bool done, DateTime? due)
    {
        var at = Path.Combine(Dir, $"{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.tick"); try { Storage.Put(at, System.Text.Encoding.UTF8.GetBytes(string.Join('\n', id, done ? "done" : "open", due?.Ticks.ToString(CultureInfo.InvariantCulture) ?? "", DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture)))); } catch (UnauthorizedAccessException e) { throw new IOException(e.Message, e); } return at;
    }
    /// <summary>The notes nobody has carried out yet, oldest first.</summary>
    public static List<Tick> Waiting()
    {
        var all = new List<Tick>(); string[] files; try { if (!Directory.Exists(Dir)) return all; files = Directory.GetFiles(Dir, "*.tick"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return all; }
        foreach (var f in files.Order(StringComparer.Ordinal)) try { var l = File.ReadAllText(f).Split('\n'); if (l.Length >= 4 && long.TryParse(l[3], out var at) && at is > 0 and < 3155378975999999999) all.Add(new(f, l[0], l[1] == "done", long.TryParse(l[2], out var due) && due is > 0 and < 3155378975999999999 ? new DateTime(due) : null, new DateTime(at))); else Forget(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // (just carried out)
        return all;
    }
    public static bool Forget(string file) { try { if (!File.Exists(file)) return false; File.Delete(file); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }

    /// <summary>What a note does to its reminder. False: it is so already.</summary>
    public static bool Apply(Reminder r, Tick t)
    {
        if (t.Done) { if (r.Completed || r.Due != t.Due) return false; ReminderLogic.Complete(r, t.At); return true; }
        if (r.Completed) { r.Completed = false; r.CompletedAt = null; return true; }
        if (!string.IsNullOrEmpty(r.RRule) && t.Due is { } was && r.Due > was) { r.Due = was; return true; }
        return false;
    }

    /// <summary>Tells (on the UI thread, a moment later) when notes are left. Costs nothing while none are. Null: it can't be watched.</summary>
    public static IDisposable? WatchNotes(Action told) => Watch(Dir, "*.tick", told);
    /// <summary>Tells when Reminders has saved.</summary>
    public static IDisposable? WatchData(Action told) => Directory.Exists(Home) ? Watch(Home, "reminders.json", told) : null;
    static FileSystemWatcher? Watch(string dir, string filter, Action told)
    {
        try
        {
            Directory.CreateDirectory(dir); var w = new FileSystemWatcher(dir, filter) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite }; int posted = 0;
            void Saw() { if (Interlocked.Exchange(ref posted, 1) == 1) return; Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(() => { Interlocked.Exchange(ref posted, 0); told(); }, TimeSpan.FromMilliseconds(150))); }
            w.Created += (_, _) => Saw(); w.Changed += (_, _) => Saw(); w.Renamed += (_, _) => Saw(); w.Error += (_, _) => Saw(); w.EnableRaisingEvents = true; return w;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException) { Log.Warn("Reminders can't be watched: " + e.Message); return null; }
    }
}
