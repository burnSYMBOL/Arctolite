using System.Windows;
using Arctolite.Core.Notifications;
using Arctolite.Services;
using Arctolite.UI.Notifications;

namespace Arctolite.UI;

/// <summary>
/// Settings › Notifications: banners, Windows toasts, Do not disturb, the column beside Arctolite Center, Live
/// Activities, per-app switches, and the opt-in for Windows' (and Phone Link's) notifications. Saved in
/// notification-settings.json through <see cref="NotificationHub.UpdateSettings"/>.
/// </summary>
public sealed partial class SettingsPanel
{
    void NToggle(string label, string? desc, Func<NotificationSettings, bool> get, Action<NotificationSettings, bool> set)
    {
        var t = new ToggleSwitch(get(NotificationHub.Settings));
        t.Toggled += v => NotificationHub.UpdateSettings(s => set(s, v));
        Row(label, desc, t);
    }

    void NChoice<T>(string label, string? desc, (T value, string text)[] options, Func<NotificationSettings, T> get, Action<NotificationSettings, T> set) where T : struct
    {
        var cur = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.value, get(NotificationHub.Settings)));
        var chips = new ChoiceChips(options.Select(o => o.text).ToList(), Math.Max(0, cur));
        chips.SelectionChanged += i => NotificationHub.UpdateSettings(s => set(s, options[i].value));
        Row(label, desc, chips, stacked: true);
    }

    void NotificationsPage()
    {
        Section("Banners");
        NToggle("Show banners", "New notifications slide in at the top of the screen. Tap one to open it, swipe it up to put it away — it stays in Notification Center.",
            s => s.Banners, (s, v) => s.Banners = v);
        NChoice("Where", null, new[] { (BannerScope.InArctolite, "Over Arctolite (Home and its apps)"), (BannerScope.Everywhere, "Over every app") },
            s => s.BannerScope, (s, v) => s.BannerScope = v);
        NChoice("Windows notifications for Arctolite's apps", "Windows' own notification (Action Center) for an Arctolite app's news. Alarms and timers always go to Windows too, so they ring even when Arctolite is closed.",
            new[] { (WindowsToastMode.WhenAway, "When I'm not in Arctolite"), (WindowsToastMode.Always, "Always"), (WindowsToastMode.Never, "Never") },
            s => s.WindowsToasts, (s, v) => s.WindowsToasts = v);
        NChoice("Banner time", null, new[] { (3, "3 s"), (5, "5 s"), (8, "8 s"), (12, "12 s") }, s => s.BannerSeconds, (s, v) => s.BannerSeconds = v);

        Section("Do not disturb");
        var dnd = new ToggleSwitch(NotificationHub.DoNotDisturb);
        dnd.Toggled += v => { NotificationHub.SetDoNotDisturb(v); Dispatcher.BeginInvoke(Refresh); };
        var until = NotificationHub.Settings.DoNotDisturbUntilUtc;
        Row("Do not disturb", NotificationHub.DoNotDisturb && until is { } u ? $"On until {u.ToLocalTime():t}. Notifications still collect in Notification Center." : "No banners or sounds; notifications still collect in Notification Center. Also in Notification Center's header.", dnd);
        var hour = new GlassButton(NoteUi.MoonGlyph, "For 1 hour", glyphSize: 14);
        hour.Click += () => { NotificationHub.SetDoNotDisturb(true, 60); Dispatcher.BeginInvoke(Refresh); };
        Row("Quiet for an hour", null, hour);
        NToggle("Follow Windows' quiet times", "Hold banners while you present, play a full-screen game or the PC is locked. (Windows' Focus and Do not disturb have no public switch Arctolite can read; Windows still holds back its own notifications then.)",
            s => s.RespectWindowsQuiet, (s, v) => s.RespectWindowsQuiet = v);
        NToggle("Alarms and timers break through", "Alarms, timers and extreme weather alerts still show a banner during Do not disturb.",
            s => s.CriticalBreaksThrough, (s, v) => s.CriticalBreaksThrough = v);

        Section("Notification Center");
        NChoice("Beside Arctolite Center", "Opening Arctolite Center shows your notifications in a column beside it, grouped by app, until you dismiss them.",
            new[] { (ColumnSide.Left, "Left"), (ColumnSide.Right, "Right"), (ColumnSide.Off, "Off") }, s => s.Column, (s, v) => s.Column = v);
        NChoice("Keep", null, new[] { (50, "50"), (200, "200"), (500, "500") }, s => s.HistoryMax, (s, v) => s.HistoryMax = v);
        Button("Clear all notifications", $"{NotificationHub.Count} kept now.", Glyph.Delete, "Clear", () => { NotificationHub.ClearAll(); Refresh(); return Task.CompletedTask; }, danger: true);

        Section("Live Activities");
        Info("Timers, the stopwatch, recordings, downloads, what's playing and the AI island's answers, live while they run — at the top of the notification column beside Arctolite Center, never on top of your screen.");

        Section("Apps");
        foreach (var app in NotificationCatalog.Apps)
        {
            if (!Brand.HasCompanions) break;
            if (!AIGateAllows(app.Key)) continue;
            var key = app.Key;
            var t = new ToggleSwitch(NotificationHub.AppEnabled(key));
            t.Toggled += v => NotificationHub.UpdateSettings(s => s.Apps[key] = v);
            Row(app.Label, app.What + (key == "clock" ? ". Alarms ring either way." : ""), t);
        }
        NToggle("Mail: show sender and subject", "Off: “New message” only.", s => s.MailShowContent, (s, v) => s.MailShowContent = v);
        NToggle("News: one digest", "One notification per check instead of one per story.", s => s.NewsDigest, (s, v) => s.NewsDigest = v);
        Info("Arctolite Messages has its own switch for showing message text (Messages › Settings).");

        Section("Windows and Phone Link notifications");
        WindowsMirrorRows();
    }

    static bool AIGateAllows(string key) => key != "ai" || Arctolite.Core.Settings.AIGate.Enabled;

    void WindowsMirrorRows()
    {
        var stage = WindowsNotificationMirror.Stage;
        Info("Show other apps' notifications — Phone Link's texts and calls, Teams, Outlook — as Arctolite banners and in Notification Center. "
            + "Windows allows this only for an app with package identity, and only after you say yes in Windows' own prompt; you can take it back any time in Windows Settings › Privacy & security › Notifications. "
            + "Nothing is read until then. Without it, Arctolite Messages still shows your phone's new texts (it reads Phone Link itself).");
        var t = new ToggleSwitch(NotificationHub.Settings.MirrorWindows);
        t.Toggled += async v =>
        {
            if (v) await WindowsNotificationMirror.EnableAsync(); else WindowsNotificationMirror.Disable();
            Refresh();
        };
        string status = stage switch
        {
            MirrorStage.Running => "On: Windows notifications appear in Arctolite.",
            MirrorStage.NeedsPermission => "Waiting for Windows' permission. Switch it off and on to ask again.",
            MirrorStage.Denied => "Windows says no: allow Arctolite in Windows Settings › Privacy & security › Notifications.",
            MirrorStage.NeedsIdentity => "Arctolite needs its identity package first (below).",
            _ => WindowsNotificationMirror.HasIdentity ? "Off. Arctolite has package identity, so this can be switched on." : "Off.",
        };
        Row("Show Windows notifications in Arctolite", status, t);
        if (WindowsNotificationMirror.HasIdentity) return;
        Button("Identity package", "Writes the AppxManifest.xml and step-by-step instructions (build with MakeAppx, sign, register) to Arctolite's data folder.",
            Glyph.FolderOpen, "Show files…", async () => { var dir = await WindowsNotificationMirror.WriteManifestsAsync(); _host.OpenPath(dir); });
        if (WindowsNotificationMirror.PackageBesideExe is not null && !Storage.IsPortable)
            Button("Register the identity package", "Registers Arctolite.Identity.msix (beside Arctolite.exe) for you, then restart Arctolite.", Glyph.Shield, "Register", async () =>
            {
                var err = await WindowsNotificationMirror.RegisterAsync();
                _host.Toast(err is null ? "Registered. Restart Arctolite to finish." : "Couldn't register: " + err);
            });
    }
}
