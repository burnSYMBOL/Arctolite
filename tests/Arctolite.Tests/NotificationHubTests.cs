using System.Xml.Linq;
using Arctolite.Core.Notifications;
using Arctolite.Core.Persistence;

namespace Arctolite.Tests;

/// <summary>The notification hub's rules: history, grouping, per-app switches, Do not disturb, dedupe, banners, Live Activities.</summary>
public class NotificationHubTests
{
    static readonly DateTime T0 = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    static HubNotification N(string app, string title, string body = "", int minutes = 0, string tag = "",
        NotificationPriority p = NotificationPriority.Normal, NotificationSource src = NotificationSource.Arctolite) =>
        new() { App = app, AppName = app, Title = title, Body = body, TimeUtc = T0.AddMinutes(minutes), Tag = tag, Priority = p, Source = src };

    // ───────── history ─────────

    [Fact]
    public void History_is_newest_first_and_capped()
    {
        var items = new List<HubNotification>();
        for (int i = 0; i < 30; i++) NotificationHistory.Add(items, N("mail", "m" + i, minutes: i), max: 20);
        Assert.Equal(20, items.Count);
        Assert.Equal("m29", items[0].Title);
        Assert.Equal("m10", items[^1].Title);
    }

    [Fact]
    public void Out_of_order_time_goes_where_it_belongs()
    {
        var items = new List<HubNotification>();
        NotificationHistory.Add(items, N("a", "new", minutes: 10), 50);
        NotificationHistory.Add(items, N("a", "old", minutes: 1), 50);
        Assert.Equal(new[] { "new", "old" }, items.Select(x => x.Title));
    }

    [Fact]
    public void Same_tag_replaces()
    {
        var items = new List<HubNotification>();
        Assert.Equal(HistoryAdd.Added, NotificationHistory.Add(items, N("messages", "Ann", "hi", tag: "thread1"), 50));
        Assert.Equal(HistoryAdd.Replaced, NotificationHistory.Add(items, N("messages", "Ann", "hi again", 1, tag: "thread1"), 50));
        Assert.Single(items);
        Assert.Equal("hi again", items[0].Body);
        // The same tag in another app is something else.
        Assert.Equal(HistoryAdd.Added, NotificationHistory.Add(items, N("mail", "Ann", "hi", tag: "thread1"), 50));
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public void Repeats_within_the_window_are_dropped_but_not_later()
    {
        var items = new List<HubNotification>();
        NotificationHistory.Add(items, N("weather", "Flood warning", "River"), 50);
        Assert.Equal(HistoryAdd.Duplicate, NotificationHistory.Add(items, N("weather", "Flood warning", "River", 1), 50));
        Assert.Single(items);
        Assert.Equal(HistoryAdd.Added, NotificationHistory.Add(items, N("weather", "Flood warning", "River", 5), 50));
        Assert.Equal(HistoryAdd.Added, NotificationHistory.Add(items, N("weather", "Flood warning", "Other river", 5), 50));
    }

    [Fact]
    public void Grouped_per_app_newest_group_first()
    {
        var items = new List<HubNotification>();
        NotificationHistory.Add(items, N("mail", "a", minutes: 1), 50);
        NotificationHistory.Add(items, N("clock", "b", minutes: 2), 50);
        NotificationHistory.Add(items, N("mail", "c", minutes: 3), 50);
        NotificationHistory.Add(items, N("MAIL", "d", minutes: 0), 50);
        var g = NotificationHistory.Groups(items);
        Assert.Equal(2, g.Count);
        Assert.Equal("mail", g[0].App, ignoreCase: true);
        Assert.Equal(new[] { "c", "a", "d" }, g[0].Items.Select(x => x.Title));
        Assert.Equal("clock", g[1].App);
    }

    [Fact]
    public void Dismiss_one_app_and_withdraw()
    {
        var items = new List<HubNotification>();
        var a = N("mail", "a");
        NotificationHistory.Add(items, a, 50);
        NotificationHistory.Add(items, N("mail", "b", minutes: 1), 50);
        NotificationHistory.Add(items, N("clock", "c", minutes: 2, tag: "t1"), 50);
        Assert.True(NotificationHistory.Dismiss(items, a.Id));
        Assert.False(NotificationHistory.Dismiss(items, a.Id));
        Assert.Equal(1, NotificationHistory.Withdraw(items, "clock", "t1"));
        Assert.Equal(1, NotificationHistory.DismissApp(items, "mail"));
        Assert.Empty(items);
    }

    [Fact]
    public void Repair_drops_broken_entries_and_survives_a_json_round_trip()
    {
        var data = new NotificationHistoryData { Items = { N("mail", "ok"), N("", "no app"), N("mail", ""), N("clock", "x", minutes: 5) } };
        data.Items[3].Id = data.Items[0].Id; // duplicate id
        var back = Json.Deserialize<NotificationHistoryData>(Json.Serialize(data))!;
        NotificationHistory.Repair(back, 100);
        Assert.Single(back.Items);
        Assert.Equal("ok", back.Items[0].Title);
        Assert.Equal(DateTimeKind.Utc, back.Items[0].TimeUtc.Kind);
    }

    [Fact]
    public void Age_text()
    {
        var utc = TimeZoneInfo.Utc;
        Assert.Equal("now", NotificationHistory.Age(T0, T0.AddSeconds(20), utc));
        Assert.Equal("5m ago", NotificationHistory.Age(T0, T0.AddMinutes(5), utc));
        Assert.Equal("3h ago", NotificationHistory.Age(T0, T0.AddHours(3), utc));
        Assert.Equal("Yesterday", NotificationHistory.Age(T0.AddDays(-1), T0.AddHours(1), utc));
        Assert.Equal("1 Dec", NotificationHistory.Age(new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), T0, utc));
    }

    // ───────── per-app switches and policy ─────────

    [Fact]
    public void Per_app_switches_and_defaults()
    {
        var s = new NotificationSettings();
        Assert.True(NotificationCatalog.Enabled(s, "calendar"));
        Assert.False(NotificationCatalog.Enabled(s, "news")); // off by default
        Assert.True(NotificationCatalog.Enabled(s, "unknown-app"));
        s.Apps["calendar"] = false;
        s.Apps["news"] = true;
        Assert.False(NotificationCatalog.Enabled(s, "Calendar"));
        Assert.True(NotificationCatalog.Enabled(s, "news"));
        var d = NotificationPolicy.Decide(N("calendar", "x"), s, new HubContext(true, false, T0));
        Assert.Equal(HubDelivery.Nothing, d);
    }

    [Fact]
    public void Every_catalog_app_is_unique_and_important_ones_default_on()
    {
        Assert.Equal(NotificationCatalog.Apps.Count, NotificationCatalog.Apps.Select(a => a.Key).Distinct().Count());
        foreach (var k in new[] { "calendar", "reminders", "clock", "mail", "messages", "weather" })
            Assert.True(NotificationCatalog.Get(k)!.DefaultOn, k);
    }

    [Fact]
    public void Banner_in_arctolite_and_toast_when_away()
    {
        var s = new NotificationSettings();
        var inside = NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(true, false, T0));
        Assert.Equal(new HubDelivery(true, true, false), inside);
        var away = NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(false, false, T0));
        Assert.Equal(new HubDelivery(true, false, true), away);
        s.BannerScope = BannerScope.Everywhere;
        Assert.Equal(new HubDelivery(true, true, true), NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(false, false, T0)));
        s.WindowsToasts = WindowsToastMode.Never;
        Assert.False(NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(false, false, T0)).WindowsToast);
        s.WindowsToasts = WindowsToastMode.Always;
        Assert.True(NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(true, false, T0)).WindowsToast);
    }

    [Fact]
    public void Banners_off_means_toast_even_inside()
    {
        var s = new NotificationSettings { Banners = false };
        Assert.Equal(new HubDelivery(true, false, true), NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(true, false, T0)));
    }

    [Fact]
    public void Passive_goes_to_history_only()
    {
        var d = NotificationPolicy.Decide(N("files", "done", p: NotificationPriority.Passive), new NotificationSettings(), new HubContext(true, false, T0));
        Assert.True(d.Record);
        Assert.False(d.Banner);
    }

    [Fact]
    public void Do_not_disturb_keeps_history_and_lets_critical_through()
    {
        var s = new NotificationSettings { DoNotDisturb = true };
        var c = new HubContext(true, false, T0);
        Assert.Equal(new HubDelivery(true, false, false), NotificationPolicy.Decide(N("mail", "x"), s, c));
        var alarm = NotificationPolicy.Decide(N("clock", "Alarm", p: NotificationPriority.Critical), s, c);
        Assert.True(alarm.Banner);
        Assert.True(alarm.WindowsToast);
        s.CriticalBreaksThrough = false;
        Assert.False(NotificationPolicy.Decide(N("clock", "Alarm", p: NotificationPriority.Critical), s, c).Banner);
        Assert.True(NotificationPolicy.Decide(N("clock", "Alarm", p: NotificationPriority.Critical), s, c).WindowsToast); // the alarm still rings
    }

    [Fact]
    public void Do_not_disturb_until_a_time()
    {
        var s = new NotificationSettings { DoNotDisturb = true, DoNotDisturbUntilUtc = T0.AddHours(1) };
        Assert.True(NotificationPolicy.DndActive(s, T0));
        Assert.False(NotificationPolicy.DndActive(s, T0.AddHours(2)));
        Assert.True(NotificationPolicy.Decide(N("mail", "x"), s, new HubContext(true, false, T0.AddHours(2))).Banner);
    }

    [Fact]
    public void Windows_quiet_hours_hold_banners_when_respected()
    {
        var s = new NotificationSettings();
        var c = new HubContext(true, true, T0);
        Assert.False(NotificationPolicy.Decide(N("mail", "x"), s, c).Banner);
        s.RespectWindowsQuiet = false;
        Assert.True(NotificationPolicy.Decide(N("mail", "x"), s, c).Banner);
        Assert.True(NotificationPolicy.IsWindowsQuiet(4)); // presentation
        Assert.True(NotificationPolicy.IsWindowsQuiet(3)); // full-screen game
        Assert.False(NotificationPolicy.IsWindowsQuiet(5)); // accepts notifications
    }

    [Fact]
    public void Mirrored_windows_notifications_need_the_opt_in_and_never_toast_again()
    {
        var s = new NotificationSettings();
        var n = N("win:Microsoft.YourPhone_8wekyb3d8bbwe!App", "Ann", "hi", src: NotificationSource.Windows);
        Assert.Equal(HubDelivery.Nothing, NotificationPolicy.Decide(n, s, new HubContext(true, false, T0)));
        s.MirrorWindows = true;
        var d = NotificationPolicy.Decide(n, s, new HubContext(false, false, T0));
        Assert.True(d.Record);
        Assert.False(d.WindowsToast);
        s.MirrorMuted.Add("microsoft.yourphone_8wekyb3d8bbwe!app");
        Assert.False(NotificationPolicy.Decide(n, s, new HubContext(true, false, T0)).Record);
        Assert.True(MirrorRules.IsPhoneLink("Microsoft.YourPhone_8wekyb3d8bbwe!App"));
        Assert.True(MirrorRules.IsOwn("Arctolite.Clock"));
    }

    [Fact]
    public void Sanitize_repairs_settings()
    {
        var s = new NotificationSettings { BannerSeconds = 0, HistoryMax = 5_000_000, Column = (ColumnSide)77, WindowsToasts = (WindowsToastMode)9 };
        s.Apps = new Dictionary<string, bool> { ["Mail"] = false, [" "] = true };
        s.MirrorMuted = new() { "a", "A", "" };
        NotificationSettingsRules.Sanitize(s);
        Assert.Equal(2, s.BannerSeconds);
        Assert.Equal(NotificationSettingsRules.MaxHistory, s.HistoryMax);
        Assert.Equal(ColumnSide.Left, s.Column);
        Assert.Equal(WindowsToastMode.WhenAway, s.WindowsToasts);
        Assert.False(s.Apps["mail"]);
        Assert.Single(s.Apps);
        Assert.Single(s.MirrorMuted);
    }

    [Fact]
    public void Settings_round_trip_keeps_case_insensitive_switches()
    {
        var s = new NotificationSettings();
        s.Apps["Calendar"] = false;
        var back = Json.Deserialize<NotificationSettings>(Json.Serialize(s))!;
        NotificationSettingsRules.Sanitize(back);
        Assert.False(NotificationCatalog.Enabled(back, "calendar"));
    }

    // ───────── toast XML and privacy ─────────

    [Fact]
    public void Toast_xml_is_read_for_title_body_link_and_urgency()
    {
        var xml = "<toast scenario=\"alarm\" activationType=\"protocol\" launch=\"arctolite-clock:alarm/1\"><visual><binding template=\"ToastGeneric\">"
            + "<text>Wake up</text><text>07:00</text><text>Snooze 5</text></binding></visual><actions><input id=\"s\"><selection content=\"x\"/></input></actions></toast>";
        var p = ToastText.Parse(xml);
        Assert.Equal("Wake up", p.Title);
        Assert.Equal("07:00\nSnooze 5", p.Body);
        Assert.Equal("arctolite-clock:alarm/1", p.Launch);
        Assert.Equal(NotificationPriority.Critical, p.Priority);
        Assert.Equal(NotificationPriority.TimeSensitive, ToastText.Parse("<toast scenario=\"reminder\"><visual><binding><text>a</text></binding></visual></toast>").Priority);
        Assert.Equal("", ToastText.Parse("not xml").Title);
    }

    [Fact]
    public void Built_toast_is_valid_and_escaped()
    {
        var xml = ToastText.Build("A & B", "<b>", "arctolite-mail:x?a=1&b=2");
        var p = ToastText.Parse(xml);
        Assert.Equal("A & B", p.Title);
        Assert.Equal("<b>", p.Body);
        Assert.Equal("arctolite-mail:x?a=1&b=2", p.Launch);
    }

    [Fact]
    public void Mail_privacy_hides_sender_and_subject()
    {
        Assert.Equal(("Mail", "New message"), NotificationPrivacy.Mail("Ann", "Secret", 1, showContent: false));
        Assert.Equal(("Mail", "3 new messages"), NotificationPrivacy.Mail("Ann", "Secret", 3, showContent: false));
        Assert.Equal(("Ann", "Hi"), NotificationPrivacy.Mail("Ann", "Hi", 1, showContent: true));
        Assert.Equal(("Ann", "(no subject)  (+1 more)"), NotificationPrivacy.Mail("Ann", "", 2, showContent: true));
    }

    // ───────── banners ─────────

    [Fact]
    public void Banners_stack_queue_and_expire()
    {
        var q = new BannerQueue();
        var list = Enumerable.Range(0, 5).Select(i => N("mail", "b" + i)).ToList();
        foreach (var n in list) q.Push(n, T0, 5);
        Assert.Equal(3, q.Visible.Count);
        Assert.Equal(2, q.Waiting);
        Assert.Equal("b2", q.Visible[0].Title); // newest on top
        Assert.False(q.Expire(T0.AddSeconds(10), 5, held: true));
        Assert.True(q.Expire(T0.AddSeconds(6), 5));
        Assert.Equal(new[] { "b3", "b4" }, q.Visible.Select(x => x.Title));
        Assert.True(q.Remove(q.Visible[0].Id, T0.AddSeconds(6), 5));
        Assert.Single(q.Visible);
    }

    [Fact]
    public void Banner_with_same_tag_updates_in_place_and_critical_stays_longer()
    {
        var q = new BannerQueue();
        q.Push(N("messages", "Ann", "1", tag: "t"), T0, 5);
        q.Push(N("messages", "Ann", "2", tag: "t"), T0, 5);
        Assert.Single(q.Visible);
        Assert.Equal("2", q.Visible[0].Body);
        Assert.Equal(TimeSpan.FromSeconds(60), BannerQueue.Lifetime(N("clock", "a", p: NotificationPriority.Critical), 5));
        Assert.Equal(TimeSpan.FromSeconds(10), BannerQueue.Lifetime(N("calendar", "a", p: NotificationPriority.TimeSensitive), 5));
    }

    // ───────── Live Activities ─────────

    [Fact]
    public void Live_activity_start_update_end()
    {
        var b = new LiveActivityBoard();
        int changes = 0;
        b.Changed += () => changes++;
        b.Start(new LiveActivity { Id = "dl", App = "ai", Title = "Model", Kind = LiveKind.Progress, Progress = 0.1 });
        Assert.True(b.Update("dl", a => a.Progress = 1.7));
        Assert.Equal(1.0, b.Get("dl")!.Progress);
        Assert.Equal("100%", LiveActivityBoard.ValueText(b.Get("dl")!, T0));
        Assert.False(b.Update("nope", _ => { }));
        b.Start(new LiveActivity { Id = "dl", App = "ai", Title = "Model again", Kind = LiveKind.Progress });
        Assert.Equal(1, b.Count);
        Assert.Equal("", LiveActivityBoard.ValueText(b.Get("dl")!, T0)); // indeterminate
        Assert.True(b.End("dl"));
        Assert.False(b.End("dl"));
        Assert.Equal(4, changes);
    }

    [Fact]
    public void Live_activity_snapshots_are_copies()
    {
        var b = new LiveActivityBoard();
        b.Start(new LiveActivity { Id = "x", Title = "a" });
        b.Items[0].Title = "changed outside";
        Assert.Equal("a", b.Get("x")!.Title);
        Assert.Throws<ArgumentException>(() => b.Start(new LiveActivity()));
    }

    [Fact]
    public void Countdown_and_elapsed_text()
    {
        var timer = new LiveActivity { Id = "t", Kind = LiveKind.Countdown, EndsUtc = T0.AddSeconds(299.2) };
        Assert.Equal("5:00", LiveActivityBoard.ValueText(timer, T0));
        Assert.Equal("0:00", LiveActivityBoard.ValueText(timer, T0.AddMinutes(10)));
        var watch = new LiveActivity { Id = "s", Kind = LiveKind.Elapsed, StartedUtc = T0 };
        Assert.Equal("1:02:03", LiveActivityBoard.ValueText(watch, T0.AddSeconds(3723.9)));
        watch.Paused = true;
        watch.FrozenValue = TimeSpan.FromSeconds(65);
        Assert.Equal("1:05", LiveActivityBoard.ValueText(watch, T0.AddHours(5)));
        Assert.False(LiveActivityBoard.Ticks(watch));
        Assert.True(LiveActivityBoard.Ticks(timer));
    }

    [Fact]
    public void Primary_prefers_recording_then_the_soonest_timer()
    {
        var b = new LiveActivityBoard();
        b.Start(new LiveActivity { Id = "late", Kind = LiveKind.Countdown, EndsUtc = T0.AddMinutes(30) });
        b.Start(new LiveActivity { Id = "soon", Kind = LiveKind.Countdown, EndsUtc = T0.AddMinutes(2) });
        b.Start(new LiveActivity { Id = "music", Kind = LiveKind.Plain });
        Assert.Equal("soon", b.Primary(T0)!.Id);
        b.Start(new LiveActivity { Id = "rec", Kind = LiveKind.Elapsed, StartedUtc = T0, Alert = true });
        Assert.Equal("rec", b.Primary(T0)!.Id);
        Assert.Equal(4, b.EndApp(""));
        Assert.Null(new LiveActivityBoard().Primary(T0));
    }

    [Fact]
    public void Board_caps_activities_dropping_plain_ones_first()
    {
        var b = new LiveActivityBoard();
        b.Start(new LiveActivity { Id = "plain", Kind = LiveKind.Plain });
        for (int i = 0; i < LiveActivityBoard.MaxActivities; i++) b.Start(new LiveActivity { Id = "t" + i, Kind = LiveKind.Countdown, EndsUtc = T0 });
        Assert.Equal(LiveActivityBoard.MaxActivities, b.Count);
        Assert.Null(b.Get("plain"));
    }

    // ───────── identity package ─────────

    [Fact]
    public void Identity_manifest_is_valid_xml_with_the_listener_capability()
    {
        var xml = IdentityPackage.Manifest("3.11.0");
        var doc = XDocument.Parse(xml);
        XNamespace f = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        XNamespace uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
        var id = doc.Root!.Element(f + "Identity")!;
        Assert.Equal(IdentityPackage.PackageName, (string?)id.Attribute("Name"));
        Assert.Equal("3.11.0.0", (string?)id.Attribute("Version"));
        Assert.Contains(doc.Descendants(uap3 + "Capability"), c => (string?)c.Attribute("Name") == "userNotificationListener");
        Assert.Equal("Arctolite.exe", (string?)doc.Descendants(f + "Application").Single().Attribute("Executable"));
        var unsigned = XDocument.Parse(IdentityPackage.Manifest("3.11.0", unsigned: true));
        Assert.Contains("OID.2.25.311729368913984317654407730594956997722=1", (string?)unsigned.Root!.Element(f + "Identity")!.Attribute("Publisher"));
        var el = XElement.Parse(IdentityPackage.AppManifestElement());
        Assert.Equal(IdentityPackage.PackageName, (string?)el.Attribute("packageName"));
        Assert.Equal(IdentityPackage.ApplicationId, (string?)el.Attribute("applicationId"));
    }

    [Theory]
    [InlineData("3.11.0", "3.11.0.0")]
    [InlineData("3.11.0-beta+abc", "3.11.0.0")]
    [InlineData("1.2.3.4.5", "1.2.3.4")]
    [InlineData("99999", "65535.0.0.0")]
    [InlineData("", "0.0.0.0")]
    public void Package_version(string v, string want) => Assert.Equal(want, IdentityPackage.PackageVersion(v));

    [Fact]
    public void Mirror_stages()
    {
        Assert.Equal(MirrorStage.Off, MirrorRules.Stage(false, true, 1));
        Assert.Equal(MirrorStage.NeedsIdentity, MirrorRules.Stage(true, false, 1));
        Assert.Equal(MirrorStage.NeedsPermission, MirrorRules.Stage(true, true, 0));
        Assert.Equal(MirrorStage.Denied, MirrorRules.Stage(true, true, 2));
        Assert.Equal(MirrorStage.Running, MirrorRules.Stage(true, true, 1));
    }
}

public class NotificationDigestTests
{
    [Fact]
    public void Digest_text()
    {
        Assert.Equal(("", ""), NotificationDigest.Stories(Array.Empty<(string, string)>()));
        Assert.Equal(("Verge", "A"), NotificationDigest.Stories(new[] { ("Verge", "A") }));
        var many = NotificationDigest.Stories(new[] { ("V", "a"), ("V", "b"), ("", "c"), ("W", "d"), ("W", "e") });
        Assert.Equal("5 new stories", many.Title);
        Assert.Equal("V: a\nV: b\nc\nand 2 more", many.Body);
        Assert.Equal("2 new episodes", NotificationDigest.Stories(new[] { ("P", "1"), ("P", "2") }, "episode", "episodes").Title);
    }
}

public class SkyAlertTests
{
    [Fact]
    public void Plans_meteor_peaks_moons_and_eclipses_in_the_future_in_order()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var plan = SkyAlerts.Plan(now, TimeZoneInfo.Utc, 45);
        Assert.Contains(plan, a => a.Title.StartsWith("Geminids"));
        Assert.Contains(plan, a => a.Title == "Full Moon tonight");
        Assert.Contains(plan, a => a.Title == "New Moon tonight");
        Assert.All(plan, a => Assert.True(a.WhenLocal > now));
        Assert.Equal(plan.OrderBy(a => a.WhenLocal).Select(a => a.Key), plan.Select(a => a.Key));
        Assert.Equal(plan.Count, plan.Select(a => a.Key).Distinct().Count());
        // 2027-02-06 annular solar eclipse lies within a 70-day plan.
        Assert.Contains(SkyAlerts.Plan(now, TimeZoneInfo.Utc, 70), a => a.Key.StartsWith("eclipse-202702"));
    }
}

public class IdentityManifestFileTests
{
    static string? Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Arctolite.slnx"))) return d.FullName;
        return null;
    }

    [Fact]
    public void The_identity_build_manifest_matches_the_identity_package()
    {
        if (Repo() is not { } repo) return; // not run from the source tree
        var path = Path.Combine(repo, "src", "ArctoliteLaunch", "app.identity.manifest");
        var doc = System.Xml.Linq.XDocument.Load(path);
        System.Xml.Linq.XNamespace msix = "urn:schemas-microsoft-com:msix.v1";
        var el = doc.Descendants(msix + "msix").Single();
        var want = System.Xml.Linq.XElement.Parse(IdentityPackage.AppManifestElement());
        foreach (var a in new[] { "publisher", "packageName", "applicationId" })
            Assert.Equal((string?)want.Attribute(a), (string?)el.Attribute(a));
        // The normal manifest stays without it (no identity unless built on purpose).
        Assert.DoesNotContain("msix", File.ReadAllText(Path.Combine(repo, "src", "ArctoliteLaunch", "app.manifest")));
    }
}

public class CriticalAlwaysRingsTests
{
    [Xunit.Fact]
    public void Alarm_from_a_switched_off_app_still_rings()
    {
        var s = new Arctolite.Core.Notifications.NotificationSettings();
        s.Apps["clock"] = false;
        var alarm = new Arctolite.Core.Notifications.HubNotification { App = "clock", Title = "Alarm", Priority = Arctolite.Core.Notifications.NotificationPriority.Critical };
        var d = Arctolite.Core.Notifications.NotificationPolicy.Decide(alarm, s, new Arctolite.Core.Notifications.HubContext(true, false, System.DateTime.UtcNow));
        Xunit.Assert.True(d.WindowsToast);
        var plain = new Arctolite.Core.Notifications.HubNotification { App = "clock", Title = "x" };
        Xunit.Assert.Equal(Arctolite.Core.Notifications.HubDelivery.Nothing,
            Arctolite.Core.Notifications.NotificationPolicy.Decide(plain, s, new Arctolite.Core.Notifications.HubContext(true, false, System.DateTime.UtcNow)));
    }
}
