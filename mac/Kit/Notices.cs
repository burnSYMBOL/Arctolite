using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls.ApplicationLifetimes;

namespace Arctolite.Services;

/// <summary>How a notification comes back: once, every day or every week at the same time.</summary>
public enum NoticeRepeat { Once, Day, Week }

/// <summary>A notification for macOS to show at a time, whether the app runs or not.</summary>
/// <param name="Id">Stable: the same id replaces the earlier one, and comes back when it's clicked.</param>
/// <param name="At">When (local time); for a repeating one the next time.</param>
public sealed record Notice(string Id, DateTime At, string Title, string Text)
{
    public NoticeRepeat Repeat { get; init; }
    /// <summary>A moment, wherever the Mac travels (a timer, a meeting), instead of a time on the clock (an alarm).</summary>
    public bool Moment { get; init; }
    /// <summary>Which buttons it has (<see cref="NoticeKind"/>).</summary>
    public string Kind { get; init; } = "";
    /// <summary>A sound file in the app's Resources (at most 30 seconds); empty: macOS' own notification sound.</summary>
    public string Sound { get; init; } = "";
    /// <summary>When there are more than macOS keeps, the higher numbers wait: 0 the next time of something, 1 its second time… so one thing that repeats can't crowd out the others.</summary>
    public int Turn { get; init; }
    /// <summary>Shown without a sound: the app plays its own while it runs.</summary>
    public bool Silent { get; init; }
}
/// <param name="Opens">Brings the app to the front; otherwise macOS runs the app in the background for it.</param>
public sealed record NoticeButton(string Id, string Text, bool Opens = false);
public sealed record NoticeKind(string Id, params NoticeButton[] Buttons);
public enum NoticeLeave { Unknown, NotAsked, Allowed, Refused }

/// <summary>
/// Notifications kept by macOS itself (UNUserNotificationCenter), so alarms, reminders and event alerts come with the
/// app closed and nothing of Arctolite runs for them. macOS keeps 64 per app: the nearest 60 are handed over, and more
/// follow whenever the app opens, or while it runs, as they are used up. All of it is asked for only when there is
/// something to notify about.
/// </summary>
public static unsafe partial class Notices
{
    public const int Most = 60;
    /// <summary>Whether macOS lets the app notify (Unknown until it answered).</summary>
    public static NoticeLeave Leave { get; private set; }
    public static event Action? LeaveChanged;
    /// <summary>A notification was clicked: its id and the button's id ("" for the notification itself). On the UI thread.</summary>
    public static Action<string, string>? Answered { get; set; }
    /// <summary>One came due while the app is in front: true (or no answer) shows it as usual, false shows nothing.</summary>
    public static Func<string, bool>? ShowInFront { get; set; }
    /// <summary>What macOS has been given, by id.</summary>
    public static IReadOnlyDictionary<string, Notice> Placed => _placed;
    static readonly Dictionary<string, Notice> _placed = new(); static IReadOnlyList<Notice> _wanted = []; static bool _cleared; static DispatcherTimer? _more; static NoticeKind[] _kinds = [];

    // ───────── stand-ins for the checks ─────────
    /// <summary>What "macOS" answers in the checks when it's asked for permission.</summary>
    internal static bool TestAnswer { get; set; } = true;
    internal static int TestAsked { get; private set; }
    internal static List<string> TestCleared { get; } = [];
    internal static void TestLeave(NoticeLeave l) { Leave = l; LeaveChanged?.Invoke(); }
    /// <summary>As if the app had been started again.</summary>
    internal static void TestRestart() { _placed.Clear(); _wanted = []; _cleared = false; _more?.Stop(); }

    // ───────── macOS' side ─────────
    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint super, string name, nint extra);
    [LibraryImport("/usr/lib/libobjc.A.dylib")] private static partial void objc_registerClassPair(nint c);
    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addMethod(nint c, nint sel, nint imp, string types);

    /// <summary>The notification centre; 0 outside an app bundle (it would refuse with a crash) and in the checks.</summary>
    static nint Center() { if (Mac.Quiet || Mac.Send(Mac.Send(Mac.C("NSBundle"), Mac.S("mainBundle")), Mac.S("bundleIdentifier")) == 0) return 0; Mac.Load("UserNotifications"); var c = Mac.C("UNUserNotificationCenter"); return c == 0 ? 0 : Mac.Send(c, Mac.S("currentNotificationCenter")); }

    static readonly long Started = Environment.TickCount64;
    static nint _delegate;
    /// <summary>Call in Main, before the app runs: macOS then hands over the click that started it. Asks for nothing.</summary>
    public static void Start(params NoticeKind[] kinds)
    {
        _kinds = kinds; if (Mac.Quiet) return;
        try { Mac.Pool(() => { var c = Center(); if (c == 0) return 0; Mac.Send(c, Mac.S("setDelegate:"), Delegate()); Mac.Send(c, Mac.S("setNotificationCategories:"), Categories()); return 0; }); MacApp.Ready += Look; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Notifications: " + e.Message); }
    }
    static nint Delegate()
    {
        if (_delegate != 0) return _delegate; var k = objc_allocateClassPair(Mac.C("NSObject"), "ArctoliteNotices", 0);
        class_addMethod(k, Mac.S("userNotificationCenter:willPresentNotification:withCompletionHandler:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, void>)&OnPresent, "v@:@@@?");
        class_addMethod(k, Mac.S("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, void>)&OnAnswer, "v@:@@@?");
        objc_registerClassPair(k); return _delegate = Mac.Send(Mac.Send(k, Mac.S("alloc")), Mac.S("init"));
    }
    static nint Categories()
    {
        var set = Mac.Send(Mac.C("NSMutableSet"), Mac.S("set"));
        foreach (var k in _kinds)
        {
            var acts = Mac.Send(Mac.C("NSMutableArray"), Mac.S("array")); foreach (var b in k.Buttons) Mac.Send(acts, Mac.S("addObject:"), Mac.Send(Mac.C("UNNotificationAction"), Mac.S("actionWithIdentifier:title:options:"), Mac.Str(b.Id), Mac.Str(b.Text), b.Opens ? 4 : 0));
            Mac.Send(set, Mac.S("addObject:"), Mac.Send(Mac.C("UNNotificationCategory"), Mac.S("categoryWithIdentifier:actions:intentIdentifiers:options:"), Mac.Str(k.Id), acts, Mac.Send(Mac.C("NSArray"), Mac.S("array")), 0));
        }
        return set;
    }
    static void Call(nint block) => ((delegate* unmanaged[Cdecl]<nint, void>)((nint*)block)[2])(block);
    static void Call(nint block, nint a) => ((delegate* unmanaged[Cdecl]<nint, nint, void>)((nint*)block)[2])(block, a);
    static string IdOf(nint notification) => Mac.Text(Mac.Send(Mac.Send(notification, Mac.S("request")), Mac.S("identifier")));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnPresent(nint self, nint sel, nint center, nint notification, nint done)
    {
        bool show = true; try { show = ShowInFront?.Invoke(IdOf(notification)) ?? true; } catch (Exception e) { Log.Warn("Notification: " + e.Message); } Call(done, show ? 1 << 1 | 1 << 3 | 1 << 4 : 0); // sound, list, banner
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnAnswer(nint self, nint sel, nint center, nint response, nint done)
    {
        try { string id = IdOf(Mac.Send(response, Mac.S("notification"))), button = Mac.Text(Mac.Send(response, Mac.S("actionIdentifier"))); if (button.EndsWith("DefaultActionIdentifier")) button = ""; if (!button.EndsWith("DismissActionIdentifier")) Dispatcher.UIThread.Post(() => Answer(id, button)); } catch (Exception e) { Log.Warn("Notification: " + e.Message); } Call(done);
    }
    /// <summary>Someone clicked a notification (also called by the checks).</summary>
    internal static void Answer(string id, string button)
    {
        try { Answered?.Invoke(id, button); } catch (Exception e) { Log.Error("Notification answer", e); }
        // macOS started the app only for a button such as Snooze: it goes away again, unless someone is using it.
        if (Mac.Quiet || button == "" || _kinds.SelectMany(k => k.Buttons).Any(b => b.Id == button && b.Opens) || Environment.TickCount64 - Started > 6000) return;
        DispatcherTimer.RunOnce(() => { if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow.IsActive: false } d) d.Shutdown(); }, TimeSpan.FromSeconds(1.5));
    }

    static nint _looked, _asked, _flushed; static Action<bool>? _then; static readonly ManualResetEventSlim Done = new();
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnLooked(nint block, nint settings) { var s = (long)Mac.Send(settings, Mac.S("authorizationStatus")); Now(s == 0 ? NoticeLeave.NotAsked : s == 1 ? NoticeLeave.Refused : NoticeLeave.Allowed); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnAsked(nint block, byte granted, nint error) { bool ok = granted != 0; if (error != 0) Log.Note("Notifications: " + Mac.Text(Mac.Send(error, Mac.S("localizedDescription")))); Now(ok ? NoticeLeave.Allowed : NoticeLeave.Refused); Dispatcher.UIThread.Post(() => { var t = _then; _then = null; t?.Invoke(ok); }); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnFlushed(nint block, nint list) => Done.Set();
    static void Now(NoticeLeave l) => Dispatcher.UIThread.Post(() => { if (Leave == l) return; bool first = Leave is NoticeLeave.NotAsked or NoticeLeave.Refused && l == NoticeLeave.Allowed; Leave = l; if (first) { _placed.Clear(); Set(_wanted); } LeaveChanged?.Invoke(); });
    /// <summary>Asks macOS (not the person) whether the app may notify; <see cref="LeaveChanged"/> says when that is known. Worth doing whenever the window comes to the front.</summary>
    public static void Look() => Mac.Pool(() => { var c = Center(); if (c == 0) return 0; if (_looked == 0) _looked = Mac.Block((nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnLooked); Mac.Send(c, Mac.S("getNotificationSettingsWithCompletionHandler:"), _looked); return 0; });
    /// <summary>Asks the person for permission, once ever (macOS answers by itself after that).</summary>
    public static void Ask(Action<bool>? then = null)
    {
        if (Mac.Quiet) { TestAsked++; Leave = TestAnswer ? NoticeLeave.Allowed : NoticeLeave.Refused; LeaveChanged?.Invoke(); then?.Invoke(TestAnswer); return; }
        _then = then; bool sent = Mac.Pool(() => { var c = Center(); if (c == 0) return false; if (_asked == 0) _asked = Mac.Block((nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, void>)&OnAsked); Mac.Send(c, Mac.S("requestAuthorizationWithOptions:completionHandler:"), 1 << 1 | 1 << 2, _asked); return true; }); if (!sent) { _then = null; then?.Invoke(false); }
    }
    /// <summary>Asks for permission if that was never done; call it when the person sets something to be told about.</summary>
    public static void AskOnce() { if (Leave is NoticeLeave.NotAsked || Mac.Quiet && Leave == NoticeLeave.Unknown) Ask(); }
    /// <summary>System Settings › Notifications.</summary>
    public static void OpenSettings() => Mac.OpenUrl("x-apple.systempreferences:com.apple.Notifications-Settings.extension");

    /// <summary>Makes what macOS has waiting exactly this (the nearest <see cref="Most"/> of it). Only what changed is sent.</summary>
    public static void Set(IReadOnlyList<Notice> wanted)
    {
        _wanted = wanted; var now = DateTime.Now; var next = wanted.Where(n => n.At > now.AddSeconds(1)).OrderBy(n => n.Turn).ThenBy(n => n.At).ToList(); var take = next.Take(Most).DistinctBy(n => n.Id).ToDictionary(n => n.Id);
        var gone = _placed.Keys.Where(k => !take.ContainsKey(k)).ToList(); var add = take.Values.Where(n => !_placed.TryGetValue(n.Id, out var had) || had != n).ToList(); _placed.Clear(); foreach (var (k, v) in take) _placed[k] = v;
        try { Mac.Pool(() => { var c = Center(); if (c == 0) return 0; if (!_cleared) { _cleared = true; Mac.Send(c, Mac.S("removeAllPendingNotificationRequests")); } else if (gone.Count > 0) Mac.Send(c, Mac.S("removePendingNotificationRequestsWithIdentifiers:"), Ids(gone)); foreach (var n in add) Mac.Send(c, Mac.S("addNotificationRequest:withCompletionHandler:"), Request(n), 0); return 0; }); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Notifications: " + e.Message); }
        // More than fit: hand over the rest when half of these have been shown (or tomorrow).
        _more?.Stop(); if (next.Count <= Most) return; if (_more is null) { _more = new DispatcherTimer(); _more.Tick += (_, _) => { _more!.Stop(); Set(_wanted); }; }
        var wait = next.Take(Most).OrderBy(n => n.At).ElementAt(Most / 2).At - now; _more.Interval = wait > TimeSpan.FromHours(20) ? TimeSpan.FromHours(20) : wait + TimeSpan.FromSeconds(2); _more.Start();
    }
    static nint Ids(IEnumerable<string> ids) { var a = Mac.Send(Mac.C("NSMutableArray"), Mac.S("array")); foreach (var i in ids) Mac.Send(a, Mac.S("addObject:"), Mac.Str(i)); return a; }
    static nint Request(Notice n)
    {
        var x = Mac.Send(Mac.Send(Mac.Send(Mac.C("UNMutableNotificationContent"), Mac.S("alloc")), Mac.S("init")), Mac.S("autorelease")); Mac.Send(x, Mac.S("setTitle:"), Mac.Str(n.Title)); Mac.Send(x, Mac.S("setBody:"), Mac.Str(n.Text)); if (n.Kind != "") Mac.Send(x, Mac.S("setCategoryIdentifier:"), Mac.Str(n.Kind));
        if (!n.Silent) Mac.Send(x, Mac.S("setSound:"), n.Sound == "" ? Mac.Send(Mac.C("UNNotificationSound"), Mac.S("defaultSound")) : Mac.Send(Mac.C("UNNotificationSound"), Mac.S("soundNamed:"), Mac.Str(n.Sound))); nint when;
        if (n.Moment && n.Repeat == NoticeRepeat.Once) when = Mac.SendDb(Mac.C("UNTimeIntervalNotificationTrigger"), Mac.S("triggerWithTimeInterval:repeats:"), Math.Max(1, (n.At - DateTime.Now).TotalSeconds), 0);
        else
        {
            var d = Mac.Send(Mac.Send(Mac.Send(Mac.C("NSDateComponents"), Mac.S("alloc")), Mac.S("init")), Mac.S("autorelease")); Mac.Send(d, Mac.S("setHour:"), n.At.Hour); Mac.Send(d, Mac.S("setMinute:"), n.At.Minute); Mac.Send(d, Mac.S("setSecond:"), n.At.Second); if (n.Repeat == NoticeRepeat.Week) Mac.Send(d, Mac.S("setWeekday:"), (int)n.At.DayOfWeek + 1);
            if (n.Repeat == NoticeRepeat.Once) { Mac.Send(d, Mac.S("setYear:"), n.At.Year); Mac.Send(d, Mac.S("setMonth:"), n.At.Month); Mac.Send(d, Mac.S("setDay:"), n.At.Day); } when = Mac.Send(Mac.C("UNCalendarNotificationTrigger"), Mac.S("triggerWithDateMatchingComponents:repeats:"), d, n.Repeat == NoticeRepeat.Once ? 0 : 1);
        }
        return Mac.Send(Mac.C("UNNotificationRequest"), Mac.S("requestWithIdentifier:content:trigger:"), Mac.Str(n.Id), x, when);
    }
    /// <summary>Takes some back before they show (the app tells about them itself). The next <see cref="Set"/> puts back what is still wanted.</summary>
    public static void TakeBack(IReadOnlyCollection<string> ids) { var had = ids.Where(_placed.ContainsKey).ToList(); if (had.Count == 0) return; foreach (var i in had) _placed.Remove(i); Mac.Pool(() => { var c = Center(); return c == 0 ? 0 : Mac.Send(c, Mac.S("removePendingNotificationRequestsWithIdentifiers:"), Ids(had)); }); }
    /// <summary>Shows one now, apart from those that wait (<see cref="Set"/>): the same id replaces it. <paramref name="from"/> stands under the title (whose it is); those with the same <paramref name="group"/> are stacked.</summary>
    public static void Show(string id, string title, string text, string from = "", bool silent = false, string group = "")
    {
        ShownAny = true; if (Mac.Quiet) { TestShown.Add((id, title, text, from, silent)); return; }
        Mac.Pool(() => { var c = Center(); if (c == 0) return 0; Mac.Send(c, Mac.S("addNotificationRequest:withCompletionHandler:"), Mac.Send(Mac.C("UNNotificationRequest"), Mac.S("requestWithIdentifier:content:trigger:"), Mac.Str(id), Words(title, text, from, silent, group), 0), 0); return 0; });
    }
    static nint Words(string title, string text, string from, bool silent, string group) { var x = Mac.Send(Mac.Send(Mac.Send(Mac.C("UNMutableNotificationContent"), Mac.S("alloc")), Mac.S("init")), Mac.S("autorelease")); Mac.Send(x, Mac.S("setTitle:"), Mac.Str(title)); Mac.Send(x, Mac.S("setSubtitle:"), Mac.Str(from)); Mac.Send(x, Mac.S("setBody:"), Mac.Str(text)); Mac.Send(x, Mac.S("setThreadIdentifier:"), Mac.Str(group)); if (!silent) Mac.Send(x, Mac.S("setSound:"), Mac.Send(Mac.C("UNNotificationSound"), Mac.S("defaultSound"))); return x; }
    /// <summary>Something was shown with <see cref="Show"/> in this run.</summary>
    public static bool ShownAny { get; private set; } internal static List<(string Id, string Title, string Text, string From, bool Silent)> TestShown { get; } = [];
    /// <summary>Takes shown ones out of Notification Centre (dealt with in the app).</summary>
    public static void Clear(params string[] ids) { if (ids.Length == 0) return; if (Mac.Quiet) { TestCleared.AddRange(ids); return; } Mac.Pool(() => { var c = Center(); return c == 0 ? 0 : Mac.Send(c, Mac.S("removeDeliveredNotificationsWithIdentifiers:"), Ids(ids)); }); }
    /// <summary>At the very end of Main: waits (a second at most) until macOS has everything it was sent.</summary>
    public static void Finish() { bool sent = Mac.Pool(() => { var c = Center(); if (c == 0) return false; Done.Reset(); if (_flushed == 0) _flushed = Mac.Block((nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnFlushed); Mac.Send(c, Mac.S("getPendingNotificationRequestsWithCompletionHandler:"), _flushed); return true; }); if (sent) Done.Wait(1000); }

    /// <summary>Checks that everything above exists in this macOS and that a request can be made. Touches no notification centre and asks for nothing: for an app's self-test, without a window.</summary>
    public static bool Check() => Mac.Pool(() =>
    {
        Mac.Load("UserNotifications"); foreach (var c in new[] { "UNUserNotificationCenter", "UNMutableNotificationContent", "UNNotificationSound", "UNTimeIntervalNotificationTrigger", "UNCalendarNotificationTrigger", "UNNotificationRequest", "UNNotificationAction", "UNNotificationCategory" }) if (Mac.C(c) == 0) { Console.WriteLine("missing " + c); return false; }
        var kinds = _kinds; _kinds = [new("k", new NoticeButton("a", "A"), new NoticeButton("b", "B", true))]; bool cats = Mac.Send(Categories(), Mac.S("count")) == 1 && Delegate() != 0; _kinds = kinds; bool ok = cats; var at = DateTime.Now.AddDays(1);
        foreach (var n in new[] { new Notice("once", at, "T", "B"), new Notice("day", at, "T", "B") { Repeat = NoticeRepeat.Day, Sound = "x.caf", Kind = "k" }, new Notice("week", at, "T", "B") { Repeat = NoticeRepeat.Week }, new Notice("moment", at, "T", "B") { Moment = true } })
        {
            var r = Request(n); var t = Mac.Send(r, Mac.S("trigger")); var due = Mac.Send(t, Mac.S("nextTriggerDate")); double off = due == 0 ? double.NaN : Mac.SendGetD(due, Mac.S("timeIntervalSinceNow")) - (at - DateTime.Now).TotalSeconds; bool good = Mac.Text(Mac.Send(r, Mac.S("identifier"))) == n.Id && Math.Abs(off) < 2; ok &= good; Console.WriteLine($"notification {n.Id}: {(good ? "ok" : "WRONG")} (off by {off:0.0} s)");
        }
        var now = Words("T", "B", "example.com", false, "g"); ok &= Mac.Text(Mac.Send(now, Mac.S("subtitle"))) == "example.com" && Mac.Text(Mac.Send(now, Mac.S("threadIdentifier"))) == "g" && Mac.Send(Mac.C("UNNotificationRequest"), Mac.S("requestWithIdentifier:content:trigger:"), Mac.Str("now"), now, 0) != 0; return ok;
    });
}
