using System.IO;
using System.Security;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Arctolite.Services;
using Windows.UI.Notifications;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// Windows notifications for Arctolite Calendar, Reminders and Clock, including ones that must appear while the app
/// is closed (alarms, timers, event alerts, due reminders): they are handed to Windows as scheduled toasts, which
/// Windows shows at the right time on its own.
///
/// Identity: each app has ONE notification identity, its AppUserModelID inside Arctolite ("Arctolite.Clock"; the same
/// as in earlier versions, so alarms and reminders scheduled by them are found, replaced and removed). An unpackaged app's identity is registered under HKCU\Software\Classes\AppUserModelId\&lt;id&gt; (name and
/// icon), the same way the Windows Community Toolkit does it — no Start menu shortcut is needed.
///
/// Activation: unpackaged apps can't receive the normal toast activation without a COM server, so toasts use
/// protocol activation instead: clicking one opens "arctolite-clock:alarm/ID", registered to start Arctolite.exe with
/// the app's switch ("Arctolite.exe --clock "%1""), which hands it to the running Arctolite or starts it. Snooze and Dismiss are Windows' own
/// system buttons, so they work without the app running at all.
/// </summary>
public static class AppNotifier
{
    /// <summary>The app's notification identity.</summary>
    public static string Aumid(ArctoliteAppInfo app) => app.AppUserModelId;

    /// <summary>"arctolite-clock": the address scheme toasts open the app with.</summary>
    public static string Scheme(ArctoliteAppInfo app) => "arctolite-" + app.Key;

    static readonly HashSet<string> Registered = new();

    /// <summary>Registers the notification identity and the address scheme (cheap after the first call).</summary>
    public static void EnsureRegistered(ArctoliteAppInfo app)
    {
        if (!Registered.Add(app.Key)) return;
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + Aumid(app)))
            {
                k.SetValue("DisplayName", app.Name);
                if (IconPng(app) is { } png) k.SetValue("IconUri", png);
                k.SetValue("ShowInSettings", 1, RegistryValueKind.DWord);
            }
            if (ProtocolTarget(app) is not { } target) return; // keep whatever opens it today
            var (exe, command) = target;
            using var s = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + Scheme(app));
            s.SetValue("", "URL:" + app.Name);
            s.SetValue("URL Protocol", "");
            using (var icon = s.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using var cmd = s.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", command);
        }
        catch (Exception ex) { Log.Warn($"{app.Name} notifications: " + ex.Message); }
    }

    /// <summary>What a toast's address starts: Arctolite (the installed copy when there is one) with the app's switch.</summary>
    static (string exe, string command)? ProtocolTarget(ArctoliteAppInfo app) =>
        (PinService.PinTarget, Arctolite.Core.Install.ExeNames.ProtocolCommand(PinService.PinTarget, app.Arg));

    static string? IconPng(ArctoliteAppInfo app)
    {
        var path = Path.Combine(AppHost.DataDir(app), $"notification-icon-{AppIcons.Version}.png");
        try
        {
            if (File.Exists(path)) return path;
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(AppHost.Icon(app, 128)));
            using var f = File.Create(path);
            enc.Save(f);
            return path;
        }
        catch { return File.Exists(path) ? path : null; }
    }

    static ToastNotifier? Notifier(ArctoliteAppInfo app)
    {
        EnsureRegistered(app);
        try { return ToastNotificationManager.CreateToastNotifier(Aumid(app)); }
        catch (Exception ex)
        {
            // Built with package identity (Windows notifications in Arctolite): Windows may only accept the package's
            // own identity; notifications then show as "Arctolite".
            if (Arctolite.UI.Notifications.WindowsNotificationMirror.HasIdentity)
                try { return ToastNotificationManager.CreateToastNotifier(); } catch { }
            Log.Warn($"{app.Name} toast notifier: " + ex.Message);
            return null;
        }
    }

    static Windows.Data.Xml.Dom.XmlDocument? Xml(string xml)
    {
        try
        {
            var doc = new Windows.Data.Xml.Dom.XmlDocument();
            doc.LoadXml(xml);
            return doc;
        }
        catch (Exception ex) { Log.Warn("Toast XML: " + ex.Message); return null; }
    }

    /// <summary>
    /// The app's notifications are switched off in Settings › Notifications: nothing is scheduled with Windows.
    /// (Clock is the exception: an alarm must ring; its own switches decide.)
    /// </summary>
    static bool Muted(ArctoliteAppInfo app) => app.Key != "clock" && !Arctolite.UI.Notifications.NotificationHub.AppEnabled(app.Key);

    /// <summary>Hands Windows a toast to show at <paramref name="localTime"/>, even if the app isn't running then.</summary>
    public static bool Schedule(ArctoliteAppInfo app, string group, string tag, DateTime localTime, string xml)
    {
        if (localTime <= DateTime.Now.AddSeconds(3) || Muted(app)) return false;
        Arctolite.UI.Notifications.NotificationHub.Expect(app, group, new[] { (tag, localTime, xml) }, replaceGroup: false);
        var n = Notifier(app);
        var doc = Xml(xml);
        if (n is null || doc is null) return false;
        try
        {
            var t = new ScheduledToastNotification(doc, new DateTimeOffset(localTime)) { Id = tag, Tag = tag, Group = group };
            n.AddToSchedule(t);
            return true;
        }
        catch (Exception ex) { Log.Warn($"{app.Name} schedule: " + ex.Message); return false; }
    }

    /// <summary>
    /// A ≤ 16-character id for one notification (Windows' limit) that changes whenever its time or content does,
    /// so <see cref="Sync"/> can tell what's already waiting.
    /// </summary>
    public static string TagFor(string key, DateTime when, string xml)
    {
        ulong h = 14695981039346656037;
        foreach (char c in key + "|" + when.Ticks + "|" + xml) h = (h ^ c) * 1099511628211;
        return h.ToString("x16");
    }

    /// <summary>
    /// Makes the waiting toasts of a group exactly <paramref name="wanted"/>: removes the ones no longer wanted (or
    /// changed) and adds the missing ones, leaving the rest alone — much cheaper than clearing and adding all.
    /// </summary>
    public static void Sync(ArctoliteAppInfo app, string group, IEnumerable<(string key, DateTime when, string xml)> wanted)
    {
        var n = Notifier(app);
        if (n is null) return;
        var limit = DateTime.Now.AddSeconds(3);
        var desired = new Dictionary<string, (DateTime when, string xml)>();
        if (!Muted(app))
            foreach (var (key, when, xml) in wanted)
                if (when > limit) desired[TagFor(key, when, xml)] = (when, xml);
        // The hub mirrors them: when one comes due while Arctolite runs, it's in the history and shows a banner.
        Arctolite.UI.Notifications.NotificationHub.Expect(app, group, desired.Select(d => (d.Key, d.Value.when, d.Value.xml)).ToList(), replaceGroup: true);
        try
        {
            foreach (var t in n.GetScheduledToastNotifications())
            {
                if (t.Group != group) continue;
                if (!desired.Remove(t.Tag)) { try { n.RemoveFromSchedule(t); } catch { } }
            }
        }
        catch (Exception ex) { Log.Warn($"{app.Name} sync: " + ex.Message); }
        foreach (var (tag, (when, xml)) in desired)
        {
            var doc = Xml(xml);
            if (doc is null) continue;
            try { n.AddToSchedule(new ScheduledToastNotification(doc, new DateTimeOffset(when)) { Id = tag, Tag = tag, Group = group }); }
            catch (Exception ex) { Log.Warn($"{app.Name} schedule: " + ex.Message); }
        }
    }

    /// <summary>
    /// A notification now: it goes through Arctolite's notification hub (history, in-app banner, per-app switch, Do not
    /// disturb), which hands Windows this toast when it's due (see <see cref="Arctolite.UI.Notifications.NotificationHub"/>).
    /// </summary>
    public static void Show(ArctoliteAppInfo app, string group, string tag, string xml) =>
        Arctolite.UI.Notifications.NotificationHub.FromToast(app, group, tag, xml);

    /// <summary>Shows a Windows toast now (the hub decided it should).</summary>
    internal static void ShowToast(ArctoliteAppInfo app, string group, string tag, string xml)
    {
        var n = Notifier(app);
        var doc = Xml(xml);
        if (n is null || doc is null) return;
        try { n.Show(new ToastNotification(doc) { Tag = tag, Group = group }); }
        catch (Exception ex) { Log.Warn($"{app.Name} toast: " + ex.Message); }
    }

    /// <summary>The toasts waiting in a group (tag and time).</summary>
    public static List<(string tag, DateTime when)> Scheduled(ArctoliteAppInfo app, string group)
    {
        var r = new List<(string, DateTime)>();
        try
        {
            if (Notifier(app) is { } n)
                foreach (var t in n.GetScheduledToastNotifications())
                    if (t.Group == group) r.Add((t.Tag, t.DeliveryTime.LocalDateTime));
        }
        catch (Exception ex) { Log.Warn($"{app.Name} scheduled list: " + ex.Message); }
        return r;
    }

    /// <summary>Removes waiting toasts of a group (all of them, or those matching <paramref name="where"/>).</summary>
    public static void Unschedule(ArctoliteAppInfo app, string group, Func<string, DateTime, bool>? where = null, bool keepExpected = false)
    {
        if (!keepExpected) Arctolite.UI.Notifications.NotificationHub.Unexpect(app, group, where);
        try
        {
            if (Notifier(app) is not { } n) return;
            foreach (var t in n.GetScheduledToastNotifications())
                if (t.Group == group && (where is null || where(t.Tag, t.DeliveryTime.LocalDateTime)))
                    try { n.RemoveFromSchedule(t); } catch { }
        }
        catch (Exception ex) { Log.Warn($"{app.Name} unschedule: " + ex.Message); }
    }

    /// <summary>Takes a shown toast out of Action Center (after it was handled in the app).</summary>
    public static void Withdraw(ArctoliteAppInfo app, string group, string? tag = null)
    {
        if (tag is not null) Arctolite.UI.Notifications.NotificationHub.Withdraw(app.Key, tag);
        try
        {
            if (tag is null) ToastNotificationManager.History.RemoveGroup(group, Aumid(app));
            else ToastNotificationManager.History.Remove(tag, group, Aumid(app));
        }
        catch { }
    }

    /// <summary>
    /// Opens a link from an event or reminder (which may come from a subscribed feed) in the browser or mail app:
    /// only http, https and mailto are opened, never programs or other schemes.
    /// </summary>
    public static void OpenLink(string url)
    {
        url = url.Trim();
        if (!url.Contains("://") && !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto")) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Open link: " + ex.Message); }
    }

    /// <summary>Text made safe for toast XML.</summary>
    public static string X(string? s) => SecurityElement.Escape(s ?? "") ?? "";

    /// <summary>Snooze choices (minutes) for Windows' own Snooze button.</summary>
    public static string SnoozeInput(int defaultMinutes, params int[] choices)
    {
        var all = choices.Append(defaultMinutes).Distinct().OrderBy(x => x).ToList();
        var sb = new StringBuilder($"<input id=\"snooze\" type=\"selection\" defaultInput=\"{defaultMinutes}\">");
        foreach (int m in all)
            sb.Append($"<selection id=\"{m}\" content=\"{(m % 1440 == 0 ? m / 1440 + (m == 1440 ? " day" : " days") : m % 60 == 0 ? m / 60 + (m == 60 ? " hour" : " hours") : m + " minutes")}\"/>");
        return sb.Append("</input>").ToString();
    }

    public const string SnoozeButton = "<action activationType=\"system\" arguments=\"snooze\" hint-inputId=\"snooze\" content=\"\"/>";
    public const string DismissButton = "<action activationType=\"system\" arguments=\"dismiss\" content=\"\"/>";
}

/// <summary>
/// A JSON file in an app's data folder. It remembers when it was read, so it can notice another process (an older
/// copy, a sync tool) changed it (<see cref="Refresh"/>) instead of overwriting newer
/// data with its old copy.
/// </summary>
public sealed class SharedFile<T> where T : class, new()
{
    readonly ArctoliteAppInfo _app;
    readonly string _file;
    readonly Action<T>? _fix;
    T? _value;
    DateTime _stamp;

    public SharedFile(ArctoliteAppInfo app, string file, Action<T>? fix = null) { _app = app; _file = file; _fix = fix; }

    string PathOf => System.IO.Path.Combine(AppHost.DataDir(_app), _file);
    DateTime DiskStamp() { try { return File.GetLastWriteTimeUtc(PathOf); } catch { return default; } }

    public T Value => _value ??= Load();

    T Load()
    {
        _stamp = DiskStamp();
        var v = AppHost.Load<T>(_app, _file);
        _fix?.Invoke(v);
        return v;
    }

    /// <summary>True when the file on disk is newer than what's in memory (the other process saved).</summary>
    public bool Stale => _value is not null && DiskStamp() != _stamp;

    /// <summary>Reads the file again when the other process changed it. True when it did.</summary>
    public bool Refresh()
    {
        if (!Stale) return false;
        _value = Load();
        return true;
    }

    public void Save()
    {
        AppHost.Save(_app, Value, _file);
        _stamp = DiskStamp();
    }
}
