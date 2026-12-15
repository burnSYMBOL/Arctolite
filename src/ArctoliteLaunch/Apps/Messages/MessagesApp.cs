using System.Diagnostics;
using System.IO;
using System.Windows;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Messages;

/// <summary>Everything Arctolite Messages saves (messages.json in its data folder). Phone Link's own files are never written.</summary>
public sealed class MessagesSettings : IAppLookSettings, IConversationMarks
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The phone to show when several are paired (null: the one Phone Link updated last).</summary>
    public string? DeviceId { get; set; }
    /// <summary>Windows notifications for new messages while Messages (or Arctolite Launch) runs.</summary>
    public bool Notifications { get; set; } = true;
    /// <summary>Notifications show the message itself (off: "New message" only).</summary>
    public bool NotificationText { get; set; } = true;
    /// <summary>Fetch a title for links in messages. Off by default: fetching tells the site you got the link.</summary>
    public bool LinkPreviews { get; set; }
    /// <summary>Enter sends (Shift+Enter: a new line). Off: Enter is a new line, Ctrl+Enter sends.</summary>
    public bool EnterSends { get; set; } = true;
    /// <summary>Sent bubbles: grey (3.15 default), iMessage blue / SMS green (Automatic), iPhone blue, SMS green, the accent or a custom colour.</summary>
    public SentBubbleColour SentBubbles { get; set; } = BubbleDefaults.Sent;
    /// <summary>The other people's bubbles: iPhone blue (3.15 default), SMS green, grey, the accent or a custom colour.</summary>
    public ReceivedBubbleColour ReceivedBubbles { get; set; } = BubbleDefaults.Received;
    /// <summary>The custom sent / received bubble colours (#AARRGGBB), used when the setting is Custom.</summary>
    public string? SentCustomColour { get; set; }
    public string? ReceivedCustomColour { get; set; }
    /// <summary>Colours picked lately in the bubble colour picker.</summary>
    public List<string> RecentBubbleColours { get; set; } = new();
    /// <summary>3.15's one-time move from 3.8's default (received = accent) to received iPhone blue, sent grey.</summary>
    public bool BubbleColoursMigrated { get; set; }
    public bool ShowHidden { get; set; }
    public List<string> Pinned { get; set; } = new();
    public Dictionary<string, long> Hidden { get; set; } = new();
    public Dictionary<string, long> ReadUpTo { get; set; } = new();
    public HashSet<string> MarkedUnread { get; set; } = new();
    /// <summary>What the sender looks for in Phone Link's window: edit these to fix sending after a Phone Link update.</summary>
    public PhoneLinkUiNames Automation { get; set; } = new();
    /// <summary>The "sending works by driving Phone Link" note has been shown.</summary>
    public bool SendNoteShown { get; set; }
}

/// <summary>
/// Arctolite Messages: your phone's texts as Apple Messages-style bubbles, through Microsoft Phone Link (Android, and
/// iPhone with Phone Link for iOS's limits).
///
/// This is unofficial. Reading: Phone Link keeps a copy of an Android phone's messages in SQLite files on this PC;
/// Messages copies them to its own folder and reads the copies (it never writes to Phone Link's files). An iPhone's
/// messages aren't kept in a readable file, so they're read off Phone Link's window (<see cref="PhoneLinkWindowReader"/>). Sending: Messages
/// drives Phone Link's own window with UI Automation (opens the conversation, types the text, presses Send) and
/// then checks the message reached Phone Link's store. Phone Link has to be set up, paired and running, and a
/// Phone Link update can break either part; <see cref="PhoneLinkSender"/> keeps all the automation in one place.
/// </summary>
public static class MessagesApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("messages");

    static readonly SharedFile<MessagesSettings> File_ = new(Info, "messages.json", Fix);

    static void Fix(MessagesSettings s)
    {
        if (!Enum.IsDefined(s.SentBubbles)) s.SentBubbles = BubbleDefaults.Sent;
        if (!Enum.IsDefined(s.ReceivedBubbles)) s.ReceivedBubbles = BubbleDefaults.Received;
        if (s.BubbleColoursMigrated) return;
        s.BubbleColoursMigrated = true;
        (s.SentBubbles, s.ReceivedBubbles) = BubbleDefaults.Migrate(s.SentBubbles, s.ReceivedBubbles);
    }
    public static MessagesSettings Settings => File_.Value;
    static readonly List<MessagesWindow> Windows = new();
    static bool _resident;

    public static void Save() => File_.Save();

    /// <summary>
    /// Registers the background notifier with Arctolite Launch (new-message notifications while Launch runs, with no
    /// Messages window open). Launch calls this once at start-up.
    /// </summary>
    public static void Init() =>
        FeatureHub.AddResident("messages.notify",
            () => { if (Settings.Notifications && !_resident) { _resident = true; MessagesStore.Start(); } },
            () => { if (_resident) { _resident = false; MessagesStore.Stop(); } });

    /// <summary>Opens a window. <paramref name="arg"/> may be a notification's address ("arctolite-messages:thread/DEVICE/THREAD").</summary>
    public static void Open(string? arg)
    {
        File_.Refresh();
        var target = ParseArg(arg);
        if (target is not null && Windows.LastOrDefault() is { } open)
        {
            open.BringForward();
            open.OpenThread(target.Value.Device, target.Value.Thread);
            return;
        }
        var w = new MessagesWindow();
        Windows.Add(w);
        MessagesStore.Start();
        w.Closed += (_, _) => { Windows.Remove(w); MessagesStore.Stop(); };
        w.StateChanged += (_, _) => { if (w.WindowState != WindowState.Minimized) MessagesStore.WindowShown(); };
        w.Show();
        w.Activate();
        if (target is { } t) w.OpenThread(t.Device, t.Thread);
    }

    static (string Device, long Thread)? ParseArg(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        var prefix = AppNotifier.Scheme(Info) + ":thread/";
        if (!arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = arg[prefix.Length..].Trim('/').Split('/');
        return parts.Length == 2 && long.TryParse(parts[1], out var id) ? (Uri.UnescapeDataString(parts[0]), id) : null;
    }

    /// <summary>A Messages window is on screen (not minimised): reading Phone Link's window for an iPhone only happens then.</summary>
    internal static bool AnyWindowOnScreen => Windows.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized);

    /// <summary>A window showing that conversation and in front: no notification needed for it.</summary>
    static bool Showing(string device, long thread) => Windows.Any(w => w.IsActive && w.ShowsThread(device, thread));

    // ───────── notifications ─────────

    /// <summary>New messages arrived (on the UI thread): a Windows notification per conversation, unless it's on screen.</summary>
    internal static void Announce(PhoneDevice device, PhoneLinkData data, IReadOnlyList<PhoneMessage> fresh)
    {
        if (!Settings.Notifications || fresh.Count == 0) return;
        // A burst (a phone that was offline for a while): one notification per conversation, five at most.
        foreach (var g in fresh.GroupBy(m => m.ThreadId).Take(5))
        {
            if (Showing(device.Id, g.Key)) continue;
            var last = g.Last();
            var conv = data.Conversations.FirstOrDefault(c => c.ThreadId == g.Key);
            var who = conv?.IsGroup == true ? data.Contacts.NameFor(last.Address) + " to " + conv.Title : conv?.Title ?? data.Contacts.NameFor(last.Address);
            var text = !Settings.NotificationText ? "New message"
                : g.Count() > 1 ? $"{ChatLayout.PreviewText(last)}  (+{g.Count() - 1} more)" : ChatLayout.PreviewText(last);
            if (text.Length > 200) text = text[..200] + "…";
            var launch = AppNotifier.Scheme(Info) + ":thread/" + Uri.EscapeDataString(device.Id) + "/" + g.Key;
            var xml = "<toast activationType=\"protocol\" launch=\"" + AppNotifier.X(launch) + "\"><visual><binding template=\"ToastGeneric\">"
                + "<text>" + AppNotifier.X(who) + "</text><text>" + AppNotifier.X(text) + "</text>"
                + "</binding></visual><audio src=\"ms-winsoundevent:Notification.IM\"/></toast>";
            AppNotifier.Show(Info, "messages", last.Key, xml);
        }
    }

    /// <summary>
    /// New messages seen in Phone Link's conversation list (an iPhone, read off Phone Link's window; on the UI thread):
    /// the conversation is marked unread here (its badge) unless a window in front shows it, and a notification per
    /// conversation (five at most) goes out with the list's preview of the message.
    /// </summary>
    internal static void AnnounceWindow(PhoneDevice device, PhoneLinkData data, IReadOnlyList<UiConversation> fresh)
    {
        bool marked = false;
        foreach (var c in fresh.Take(5))
        {
            long thread = PhoneLinkUiParse.ThreadIdFor(c.Title);
            if (Showing(device.Id, thread)) continue;
            marked |= Settings.MarkedUnread.Add(ConversationLogic.Key(device.Id, thread));
            if (!Settings.Notifications) continue;
            var conv = data.Conversations.FirstOrDefault(x => x.ThreadId == thread);
            var who = conv?.Title ?? c.Title;
            var text = !Settings.NotificationText ? "New message" : c.Preview;
            if (text.Length > 200) text = text[..200] + "…";
            var launch = AppNotifier.Scheme(Info) + ":thread/" + Uri.EscapeDataString(device.Id) + "/" + thread;
            var xml = "<toast activationType=\"protocol\" launch=\"" + AppNotifier.X(launch) + "\"><visual><binding template=\"ToastGeneric\">"
                + "<text>" + AppNotifier.X(who) + "</text><text>" + AppNotifier.X(text) + "</text>"
                + "</binding></visual><audio src=\"ms-winsoundevent:Notification.IM\"/></toast>";
            AppNotifier.Show(Info, "messages", AppNotifier.TagFor("ui/" + thread, DateTime.MinValue, c.Preview), xml);
        }
        if (marked) Save();
    }

    // ───────── Phone Link itself ─────────

    /// <summary>
    /// Phone Link runs. 3.18: from the event-driven <see cref="PhoneLinkProcess"/> watch while Messages is in use (no
    /// process snapshot); a one-off GetProcessesByName otherwise.
    /// </summary>
    public static bool PhoneLinkRunning
    {
        get
        {
            if (PhoneLinkProcess.Running is { } known) return known;
            try { return Process.GetProcessesByName(PhoneLinkLocator.ProcessName).Length > 0 || Process.GetProcessesByName("YourPhone").Length > 0; }
            catch (Exception) { return false; }
        }
    }

    public static bool PackageInstalled => Directory.Exists(PhoneLinkLocator.PackageFolder());

    /// <summary>Opens (or brings up) Phone Link.</summary>
    public static void OpenPhoneLink()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + PhoneLinkLocator.AppUserModelId) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            Log.Warn("Open Phone Link: " + ex.Message);
            try { Process.Start(new ProcessStartInfo("ms-phone:") { UseShellExecute = true }); } catch (Exception ex2) { Log.Warn("ms-phone: " + ex2.Message); }
        }
    }

    /// <summary>Phone Link's page in the Microsoft Store.</summary>
    public static void OpenStore()
    {
        try { Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?ProductId=9NMPJ99VJBWV") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Open Store: " + ex.Message); AppNotifier.OpenLink("https://apps.microsoft.com/detail/9NMPJ99VJBWV"); }
    }
}

/// <summary>
/// 3.18: one <see cref="Platform.ProcessWatch"/> for Phone Link (PhoneExperienceHost, or YourPhone on older builds) while
/// Messages is in use (a window, or the background notifier). Replaces the window's 15 s GetProcessesByName check and
/// the process snapshot every live re-read of Phone Link's window took.
/// </summary>
internal static class PhoneLinkProcess
{
    static readonly object Gate = new();
    static Platform.ProcessWatch? _watch;
    static int _users, _promptUsers;

    /// <summary>Raised (on a worker thread) when Phone Link started or ended.</summary>
    public static event Action? Changed;

    /// <summary>Whether Phone Link runs, or null when nobody watches (or the first scan isn't done yet).</summary>
    public static bool? Running { get { var w = _watch; return w is { Known: true } ? w.Running : null; } }

    /// <summary>Phone Link's process ids, or null when not known (callers then look themselves).</summary>
    public static IReadOnlyCollection<int>? Pids { get { var w = _watch; return w is { Known: true } ? w.Pids : null; } }

    /// <summary>
    /// Keeps the watch while the token lives. <paramref name="promptStart"/>: also notice a start in the background
    /// (no window) within 15 s, as the Messages window's banner did.
    /// </summary>
    public static IDisposable Use(bool promptStart)
    {
        lock (Gate)
        {
            if (_users++ == 0)
            {
                _watch = new Platform.ProcessWatch(new[] { PhoneLinkLocator.ProcessName, "YourPhone" }, TimeSpan.FromSeconds(15));
                _watch.Changed += Raise;
            }
            if (promptStart && _promptUsers++ == 0) _watch!.IdleRescan = true;
        }
        int released = 0;
        return new Release(() =>
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            lock (Gate)
            {
                if (promptStart && --_promptUsers == 0 && _watch is not null) _watch.IdleRescan = false;
                if (--_users == 0) { _watch?.Dispose(); _watch = null; }
            }
        });
    }

    static void Raise()
    {
        try { Changed?.Invoke(); } catch (Exception ex) { Log.Warn("Phone Link watch listener: " + ex.Message); }
    }

    sealed class Release : IDisposable
    {
        readonly Action _a;
        public Release(Action a) => _a = a;
        public void Dispose() => _a();
    }
}
