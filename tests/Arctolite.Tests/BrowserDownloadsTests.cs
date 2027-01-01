using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class BrowserDownloadsTests
{
    static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0);

    static DownloadRecord Running(string name = "file.zip") => new() { Name = name, FilePath = @"C:\Users\me\Downloads\" + name, Url = "https://example.com/" + name, State = DownloadState.Downloading };

    // ───────── state transitions ─────────

    [Fact]
    public void Completes_WithPathNameAndTotal()
    {
        var d = Running();
        DownloadMachine.Progress(d, 500, null);
        bool keep = DownloadMachine.Engine(d, EngineDownloadState.Completed, false, "None", Path.Combine(Path.GetTempPath(), "file (1).zip"), Now);
        Assert.False(keep);
        Assert.Equal(DownloadState.Done, d.State);
        Assert.Equal("file (1).zip", d.Name);
        Assert.Equal(500, d.Total);
        Assert.Equal(Now, d.Finished);
        Assert.Equal("", d.Reason);
    }

    [Fact]
    public void Pause_StaysPausedWhenEngineReportsUserPaused_AndResumes()
    {
        var d = Running();
        Assert.True(DownloadMachine.Pause(d));
        Assert.False(DownloadMachine.Pause(d)); // already paused
        Assert.True(DownloadMachine.Engine(d, EngineDownloadState.Interrupted, true, "UserPaused", null, Now));
        Assert.Equal(DownloadState.Paused, d.State);
        Assert.True(DownloadMachine.Resume(d));
        Assert.True(DownloadMachine.Engine(d, EngineDownloadState.InProgress, true, "None", null, Now));
        Assert.Equal(DownloadState.Downloading, d.State);
    }

    [Fact]
    public void Cancel_StaysCancelled()
    {
        var d = Running();
        Assert.True(DownloadMachine.Cancel(d));
        Assert.False(DownloadMachine.Engine(d, EngineDownloadState.Interrupted, false, "UserCanceled", null, Now));
        Assert.Equal(DownloadState.Cancelled, d.State);
        Assert.False(DownloadMachine.Engine(d, EngineDownloadState.InProgress, false, "None", null, Now));
        Assert.Equal(DownloadState.Cancelled, d.State);
        Assert.False(DownloadMachine.Cancel(d));
    }

    [Fact]
    public void NetworkDrop_ResumablePauses_OtherwiseFails()
    {
        var a = Running();
        Assert.True(DownloadMachine.Engine(a, EngineDownloadState.Interrupted, true, "NetworkDisconnected", null, Now));
        Assert.Equal(DownloadState.Paused, a.State);
        Assert.Equal("NetworkDisconnected", a.Reason);
        var b = Running();
        Assert.False(DownloadMachine.Engine(b, EngineDownloadState.Interrupted, false, "ServerFailed", null, Now));
        Assert.Equal(DownloadState.Failed, b.State);
        Assert.True(DownloadMachine.CanRetry(b));
        Assert.Contains("server", DownloadText.Status(b, 0, null, Now), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("FileMalicious")]
    [InlineData("FileSecurityCheckFailed")]
    [InlineData("FileBlockedByPolicy")]
    public void DangerousIsBlocked_NotRetried(string reason)
    {
        var d = Running("setup.exe");
        Assert.False(DownloadMachine.Engine(d, EngineDownloadState.Interrupted, false, reason, null, Now));
        Assert.Equal(DownloadState.Blocked, d.State);
        Assert.False(DownloadMachine.CanRetry(d));
        Assert.StartsWith("Blocked", DownloadMachine.ReasonText(reason));
        Assert.False(DownloadOpenRules.ShouldAutoOpen(d, new[] { ".exe" }));
    }

    // ───────── speed and time left ─────────

    [Fact]
    public void Rate_EstimatesTimeLeft()
    {
        var r = new DownloadRate();
        var t = Now;
        r.Add(0, t);
        Assert.Null(r.TimeLeft(0, 10_000_000)); // nothing measured yet
        r.Add(1_000_000, t.AddSeconds(1));
        Assert.Equal(1_000_000, r.BytesPerSecond, 0);
        Assert.Equal(TimeSpan.FromSeconds(9), r.TimeLeft(1_000_000, 10_000_000));
        Assert.Null(r.TimeLeft(1_000_000, 0)); // size unknown
        r.Add(1_000_100, t.AddSeconds(1.2)); // too soon: ignored
        Assert.Equal(1_000_000, r.BytesPerSecond, 0);
    }

    [Fact]
    public void Rate_SmoothsAndDecaysWhenStalled_ResetsOnPause()
    {
        var r = new DownloadRate();
        r.Add(0, Now);
        r.Add(1000, Now.AddSeconds(1));
        r.Add(1000, Now.AddSeconds(2)); // stalled
        Assert.InRange(r.BytesPerSecond, 600, 800);
        r.Reset();
        Assert.Equal(0, r.BytesPerSecond);
        Assert.Null(r.TimeLeft(0, 5000));
    }

    [Fact]
    public void Text_SpeedAndTimeLeft()
    {
        Assert.Equal("5 s left", DownloadText.TimeLeft(TimeSpan.FromSeconds(4.2)));
        Assert.Equal("3 min left", DownloadText.TimeLeft(TimeSpan.FromSeconds(150)));
        Assert.Equal("2 h left", DownloadText.TimeLeft(TimeSpan.FromHours(2)));
        Assert.Equal("1 h 30 min left", DownloadText.TimeLeft(TimeSpan.FromMinutes(90)));
        Assert.Equal("", DownloadText.Speed(0));
        Assert.EndsWith("/s", DownloadText.Speed(2 * 1024 * 1024));
        var d = Running();
        d.Total = 10 * 1024 * 1024; d.Received = 1024 * 1024;
        var line = DownloadText.Status(d, 1024 * 1024, TimeSpan.FromSeconds(9), Now);
        Assert.Contains("/s", line);
        Assert.Contains("9 s left", line);
        Assert.Equal("Just now", DownloadText.When(Now.AddSeconds(-20), Now));
        Assert.Equal("Yesterday", DownloadText.When(Now.AddDays(-1), Now));
    }

    // ───────── the saved list ─────────

    [Fact]
    public void History_SavesWithoutPrivate_LoadsRepaired()
    {
        var items = new List<DownloadRecord>
        {
            new() { Name = "a.pdf", State = DownloadState.Done, When = Now, Reason = "", Mime = "application/pdf" },
            new() { Name = "secret.pdf", State = DownloadState.Done, When = Now, Private = true },
            new() { Name = "b.zip", State = DownloadState.Downloading, When = Now.AddMinutes(-1) },
            new() { Name = "c.zip", State = DownloadState.Paused, When = Now.AddMinutes(-2) },
        };
        var json = DownloadHistory.Save(items);
        Assert.DoesNotContain("secret", json);
        var back = DownloadHistory.Load<DownloadRecord>(json);
        Assert.Equal(new[] { "a.pdf", "b.zip", "c.zip" }, back.Select(i => i.Name));
        Assert.Equal("application/pdf", back[0].Mime);
        Assert.All(back.Skip(1), i => { Assert.Equal(DownloadState.Failed, i.State); Assert.Equal("UserShutdown", i.Reason); });
    }

    [Fact]
    public void History_ReadsOldFiles_AndBadInput()
    {
        // 3.19's file: no Reason/Mime/Finished, state as a number.
        var old = "[{\"Id\":\"x\",\"Name\":\"old.zip\",\"FilePath\":\"C:\\\\d\\\\old.zip\",\"Url\":\"https://e.com/old.zip\",\"Total\":10,\"Received\":10,\"State\":2,\"When\":\"2026-01-01T10:00:00\"},{\"Name\":\"\"},null]";
        var list = DownloadHistory.Load<DownloadRecord>(old);
        Assert.Single(list);
        Assert.Equal(DownloadState.Done, list[0].State);
        Assert.Equal("", list[0].Reason);
        Assert.Empty(DownloadHistory.Load<DownloadRecord>("{not json"));
        Assert.Empty(DownloadHistory.Load<DownloadRecord>(null));
        Assert.Equal(DownloadState.Failed, DownloadHistory.Load<DownloadRecord>("[{\"Name\":\"z\",\"State\":99}]")[0].State);
    }

    [Fact]
    public void History_CapKeepsRunning_SearchAndClear()
    {
        var items = new List<DownloadRecord>();
        var running = Running("big.iso");
        items.Add(running);
        for (int i = 0; i < DownloadHistory.Cap + 5; i++)
            DownloadHistory.Add(items, new DownloadRecord { Name = $"f{i}.txt", State = DownloadState.Done, Url = "https://site.org/f" + i });
        Assert.Equal(DownloadHistory.Cap, items.Count);
        Assert.Contains(running, items);
        Assert.Equal("f204.txt", items[0].Name);
        Assert.Single(DownloadHistory.Search(items, "BIG"));
        Assert.Equal(items.Count, DownloadHistory.Search(items, " ").Count());
        Assert.Equal(DownloadHistory.Cap - 1, DownloadHistory.Search(items, "site.org").Count());
        DownloadHistory.ClearFinished(items);
        Assert.Equal(new[] { running }, items);
        Assert.True(DownloadHistory.ShowButton(items, Now));
        Assert.Equal(0, DownloadHistory.RunningProgress(items));
        running.Total = 100; running.Received = 25;
        Assert.Equal(0.25, DownloadHistory.RunningProgress(items), 3);
        Assert.False(DownloadHistory.ShowButton(new[] { new DownloadRecord { Name = "x", State = DownloadState.Done, When = Now.AddDays(-2) } }, Now));
    }

    // ───────── opening ─────────

    [Fact]
    public void AutoOpen_OnlyListedNonPrograms()
    {
        var pdf = new DownloadRecord { Name = "Report.PDF", State = DownloadState.Done };
        Assert.True(DownloadOpenRules.ShouldAutoOpen(pdf, new[] { ".pdf" }));
        Assert.False(DownloadOpenRules.ShouldAutoOpen(pdf, Array.Empty<string>()));
        Assert.False(DownloadOpenRules.ShouldAutoOpen(new DownloadRecord { Name = "x.pdf", State = DownloadState.Downloading }, new[] { ".pdf" }));
        var exe = new DownloadRecord { Name = "setup.EXE", State = DownloadState.Done };
        Assert.False(DownloadOpenRules.ShouldAutoOpen(exe, new[] { ".exe" }));
        Assert.True(DownloadOpenRules.IsExecutable("run.ps1"));
        Assert.False(DownloadOpenRules.CanAlwaysOpen("setup.msi"));
        Assert.False(DownloadOpenRules.CanAlwaysOpen("README"));
        Assert.True(DownloadOpenRules.CanAlwaysOpen("photo.jpg"));
    }

    [Fact]
    public void Types_AreNormalizedAndCleaned()
    {
        Assert.Equal(".pdf", DownloadOpenRules.NormalizeType("PDF"));
        Assert.Equal(".txt", DownloadOpenRules.NormalizeType("*.txt"));
        Assert.Null(DownloadOpenRules.NormalizeType(".exe"));
        Assert.Null(DownloadOpenRules.NormalizeType("bat"));
        Assert.Null(DownloadOpenRules.NormalizeType("a b"));
        Assert.Null(DownloadOpenRules.NormalizeType(""));
        Assert.Equal(new[] { ".pdf", ".txt" }, DownloadOpenRules.Clean(new[] { "pdf", ".PDF", "exe", "txt", "" }));
    }

    [Fact]
    public void CardNotificationAndReader()
    {
        Assert.True(DownloadOpenRules.ShowCard(true, false));
        Assert.False(DownloadOpenRules.ShowCard(true, true));
        Assert.False(DownloadOpenRules.ShowCard(false, false));
        var done = new DownloadRecord { Name = "a.pdf", State = DownloadState.Done };
        Assert.True(DownloadOpenRules.Notify(done, browserInFront: false));
        Assert.False(DownloadOpenRules.Notify(done, browserInFront: true));
        Assert.False(DownloadOpenRules.Notify(new DownloadRecord { Name = "a", State = DownloadState.Cancelled }, false));
        Assert.Equal("reader", DownloadOpenRules.OwnApp("a.PDF", true));
        Assert.Null(DownloadOpenRules.OwnApp("a.pdf", false));
        Assert.Null(DownloadOpenRules.OwnApp("a.epub", true));
    }

    [Fact]
    public void Sanitizer_DropsProgramsFromAutoOpen()
    {
        var s = new AppSettings();
        s.Browser.AutoOpenTypes = new() { "PDF", ".exe", ".pdf", "cmd", "zip" };
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(new[] { ".pdf", ".zip" }, s.Browser.AutoOpenTypes);
        Assert.True(new BrowserSettings().DownloadCard);
        Assert.False(new BrowserSettings().OpenPdfsInReader);
    }
}
