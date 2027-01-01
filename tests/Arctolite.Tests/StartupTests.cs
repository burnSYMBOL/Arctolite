using Arctolite.Core.Settings;
using Arctolite.Core.Startup;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

/// <summary>3.18: the start-up queue's order and timing, the idle memory trim decision, and device-class detection.</summary>
[Collection("DeviceProfile")]
public class StartupTests
{
    static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    static List<string> RunAll(StartupQueue<int> q, double stepMs = 10, double maxMs = 20000)
    {
        var order = new List<string>();
        TimeSpan? last = null;
        double lastAt = 0;
        for (double t = 0; t <= maxMs && q.Count > 0; t += stepMs)
        {
            if (q.TryTake(Ms(t), last is null ? null : Ms(t - lastAt), out var job))
            {
                order.Add($"{job.Name}@{t:0}");
                last = Ms(0); lastAt = t;
            }
        }
        return order;
    }

    [Fact]
    public void Queue_RunsByStageThenOrderAdded_NeverEarlierStageLast()
    {
        var q = new StartupQueue<int>();
        q.Add("update", StartupStage.Idle, 0);
        q.Add("scan", StartupStage.Soon, 0);
        q.Add("edges", StartupStage.FirstFrame, 0);
        q.Add("messages", StartupStage.Soon, 0);
        q.Add("shortcuts", StartupStage.FirstFrame, 0);
        q.Add("icons", StartupStage.Later, 0);
        Assert.Equal(new[] { "edges", "shortcuts", "scan", "messages", "icons", "update" }, q.Pending().Select(j => j.Name));
        var ran = RunAll(q).Select(s => s.Split('@')[0]).ToList();
        Assert.Equal(new[] { "edges", "shortcuts", "scan", "messages", "icons", "update" }, ran);
    }

    [Fact]
    public void Queue_AJobNeededNow_CanBeTakenOutOfTurn_Once()
    {
        var q = new StartupQueue<int>();
        q.Add("edges", StartupStage.FirstFrame, 1);
        q.Add("app library scan", StartupStage.Soon, 2);
        q.Add("update", StartupStage.Idle, 3);
        Assert.True(q.TryTakeNamed("app library scan", out var job)); // the user opened search first
        Assert.Equal(2, job.Payload);
        Assert.False(q.TryTakeNamed("app library scan", out _)); // never twice
        Assert.False(q.TryTakeNamed("missing", out _));
        Assert.Equal(new[] { "edges", "update" }, q.Pending().Select(j => j.Name));
    }

    [Fact]
    public void Queue_StagesWaitForTheirDelay_AndJobsAreAGapApart()
    {
        var q = new StartupQueue<int>();
        q.Add("a", StartupStage.FirstFrame, 0);
        q.Add("b", StartupStage.FirstFrame, 0);
        q.Add("c", StartupStage.Soon, 0);
        q.Add("d", StartupStage.Idle, 0);
        var ran = RunAll(q).Select(s => (name: s.Split('@')[0], at: double.Parse(s.Split('@')[1]))).ToList();
        Assert.Equal(0, ran[0].at);
        Assert.True(ran[1].at >= 150, $"gap: {ran[1].at}");
        Assert.True(ran[2].at >= 1000 && ran[2].at < 1100, $"soon: {ran[2].at}");
        Assert.True(ran[3].at >= 3000 && ran[3].at < 3100, $"idle: {ran[3].at}");
    }

    [Fact]
    public void Queue_NextDue_ReportsTheWait_AndNullWhenEmpty()
    {
        var q = new StartupQueue<int>();
        Assert.Null(q.NextDue(TimeSpan.Zero, null));
        q.Add("later", StartupStage.Later, 0);
        Assert.Equal(Ms(2000), q.NextDue(TimeSpan.Zero, null));
        Assert.Equal(Ms(500), q.NextDue(Ms(1500), null));
        Assert.Equal(TimeSpan.Zero, q.NextDue(Ms(2500), null));
        // The gap wins when it's longer than what the stage still needs.
        Assert.Equal(Ms(100), q.NextDue(Ms(2500), Ms(50)));
        Assert.False(q.TryTake(Ms(1999), null, out _));
        Assert.True(q.TryTake(Ms(2000), null, out var j));
        Assert.Equal("later", j.Name);
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void Queue_LateAddsKeepTheOrder_EarlierStageGoesFirst()
    {
        var q = new StartupQueue<int>();
        q.Add("idle", StartupStage.Idle, 0);
        Assert.False(q.TryTake(Ms(500), null, out _));
        q.Add("first", StartupStage.FirstFrame, 0); // added after the queue began (e.g. by a job): still before Idle
        Assert.True(q.TryTake(Ms(500), null, out var j));
        Assert.Equal("first", j.Name);
    }

    [Fact]
    public void Queue_ScaleStretchesDelays_AndIsClamped()
    {
        var q = new StartupQueue<int>(1.5);
        Assert.Equal(Ms(1500), q.StageDelay(StartupStage.Soon));
        Assert.Equal(Ms(225), q.Gap);
        q.Scale = double.NaN; Assert.Equal(1, q.Scale);
        q.Scale = -2; Assert.Equal(1, q.Scale);
        q.Scale = 100; Assert.Equal(4, q.Scale);
        q.Scale = 0.01; Assert.Equal(0.25, q.Scale);
        q.Add("odd", (StartupStage)42, 0);
        Assert.Equal(StartupStage.Idle, q.Pending()[0].Stage);
        Assert.Single(q.Drain());
        Assert.Equal(0, q.Count);
    }

    // ───────── idle trim ─────────

    static readonly DateTime T0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void IdleTrim_AfterTwoMinutesInTheBackground_Once()
    {
        var t = new IdleTrimTracker { StartupDone = true };
        Assert.Null(t.DueIn(T0)); // in the foreground: never
        t.Background(T0);
        Assert.False(t.ShouldTrim(T0.AddSeconds(119), busy: false));
        Assert.Equal(TimeSpan.FromSeconds(1), t.DueIn(T0.AddSeconds(119)));
        Assert.True(t.ShouldTrim(T0.AddMinutes(2), busy: false));
        t.MarkTrimmed();
        Assert.False(t.ShouldTrim(T0.AddMinutes(30), busy: false)); // once per idle period
        Assert.Null(t.DueIn(T0.AddMinutes(30)));
        t.Background(T0.AddMinutes(31)); // still the same period
        Assert.False(t.ShouldTrim(T0.AddMinutes(40), busy: false));
    }

    [Fact]
    public void IdleTrim_ForegroundStartsANewPeriod_AndRestartsTheClock()
    {
        var t = new IdleTrimTracker { StartupDone = true };
        t.Background(T0);
        t.Background(T0.AddMinutes(1)); // repeated: keeps the first time
        Assert.True(t.ShouldTrim(T0.AddMinutes(2), busy: false));
        t.MarkTrimmed();
        t.Foreground();
        Assert.False(t.TrimmedThisPeriod);
        t.Background(T0.AddMinutes(10));
        Assert.False(t.ShouldTrim(T0.AddMinutes(11), busy: false));
        Assert.True(t.ShouldTrim(T0.AddMinutes(12), busy: false));
    }

    [Fact]
    public void IdleTrim_NotDuringStartup_NorWhileBusy()
    {
        var t = new IdleTrimTracker();
        t.Background(T0);
        Assert.False(t.ShouldTrim(T0.AddMinutes(5), busy: false)); // start-up not over
        t.StartupDone = true;
        Assert.False(t.ShouldTrim(T0.AddMinutes(5), busy: true)); // a recording, a download…
        Assert.True(t.ShouldTrim(T0.AddMinutes(5), busy: false));
    }

    [Fact]
    public void IdleTrim_NeverWhileTheUserIsMovingThePointer()
    {
        // The blocking GC pauses the low-level mouse hook too: only once input has been quiet for a while.
        var t = new IdleTrimTracker { StartupDone = true };
        t.Background(T0);
        Assert.False(t.ShouldTrim(T0.AddMinutes(5), busy: false, sinceInput: TimeSpan.FromSeconds(2)));
        Assert.False(t.ShouldTrim(T0.AddMinutes(5), busy: false, sinceInput: IdleTrimTracker.MinInputQuiet - TimeSpan.FromSeconds(1)));
        Assert.True(t.ShouldTrim(T0.AddMinutes(5), busy: false, sinceInput: IdleTrimTracker.MinInputQuiet));
        Assert.True(t.ShouldTrim(T0.AddMinutes(5), busy: false, sinceInput: null)); // unknown
    }

    // ───────── device class ─────────

    const ulong GB = 1024UL * 1024 * 1024;
    static DeviceFacts Strong => new(RenderTier: 2, SoftwareRendering: false, InstalledRamBytes: 16 * GB, TotalRamBytes: 15 * GB, LogicalCores: 8);

    [Fact]
    public void DeviceClass_StrongPcIsStandard()
    {
        Assert.Equal(DeviceClass.Standard, DeviceClassRules.Detect(Strong));
        Assert.Empty(DeviceClassRules.LightReasons(Strong));
    }

    [Theory]
    [InlineData(1, false, 16, 8)]   // older graphics
    [InlineData(0, false, 16, 8)]
    [InlineData(2, true, 16, 8)]    // software rendering
    [InlineData(2, false, 4, 8)]    // little memory
    [InlineData(2, false, 6, 8)]
    [InlineData(2, false, 16, 4)]   // few cores
    [InlineData(2, false, 16, 2)]
    public void DeviceClass_WeakPcIsLight(int tier, bool software, int gb, int cores)
    {
        var f = new DeviceFacts(tier, software, (ulong)gb * GB, (ulong)gb * GB, cores);
        Assert.Equal(DeviceClass.Light, DeviceClassRules.Detect(f));
        Assert.NotEmpty(DeviceClassRules.LightReasons(f));
    }

    [Fact]
    public void DeviceClass_EightGigabytesIsStandard_EvenWhenWindowsReportsLess()
    {
        // Installed 8 GB: Standard. Only the usable total known (7.7 GB on an "8 GB" PC): still Standard.
        Assert.Equal(DeviceClass.Standard, DeviceClassRules.Detect(Strong with { InstalledRamBytes = 8 * GB, TotalRamBytes = 7 * GB + GB / 2 }));
        Assert.Equal(DeviceClass.Standard, DeviceClassRules.Detect(Strong with { InstalledRamBytes = 0, TotalRamBytes = 7 * GB + GB * 7 / 10 }));
        Assert.Equal(DeviceClass.Light, DeviceClassRules.Detect(Strong with { InstalledRamBytes = 0, TotalRamBytes = 6 * GB }));
    }

    [Fact]
    public void DeviceClass_UnknownValuesCountAsStandard()
    {
        Assert.Equal(DeviceClass.Standard, DeviceClassRules.Detect(new DeviceFacts(-1, false, 0, 0, 0)));
    }

    [Fact]
    public void DeviceClass_OverrideWins()
    {
        Assert.Equal(DeviceClass.Light, DeviceClassRules.Resolve(DeviceClassSetting.Light, DeviceClass.Standard));
        Assert.Equal(DeviceClass.Standard, DeviceClassRules.Resolve(DeviceClassSetting.Standard, DeviceClass.Light));
        Assert.Equal(DeviceClass.Light, DeviceClassRules.Resolve(DeviceClassSetting.Auto, DeviceClass.Light));
        Assert.Contains("Light", DeviceClassRules.Describe(Strong with { LogicalCores = 4 }, DeviceClassSetting.Auto));
        Assert.Contains("4 logical processors", DeviceClassRules.Describe(Strong with { LogicalCores = 4 }, DeviceClassSetting.Auto));
    }

    [Fact]
    public void DeviceProfile_LightHalvesTheGlowCap_AndStretchesStartup()
    {
        try
        {
            DeviceProfile.Set(Strong, DeviceClassSetting.Auto);
            Assert.Equal(12, AccentGlowLogic.MaxAnimatedPerWindow);
            Assert.Equal(1, DeviceProfile.StartupDelayScale);
            Assert.Equal(1, DeviceProfile.IdleUnloadScale);
            int changed = 0;
            void OnChanged() => changed++;
            DeviceProfile.Changed += OnChanged;
            try
            {
                DeviceProfile.Apply(DeviceClassSetting.Light);
                Assert.Equal(1, changed);
                Assert.True(DeviceProfile.IsLight);
                Assert.Equal(DeviceClass.Standard, DeviceProfile.Detected);
                Assert.Equal(6, AccentGlowLogic.MaxAnimatedPerWindow);
                Assert.Equal(GlowMode.Static, AccentGlowLogic.ModeFor(GlowMode.Animated, 6));
                Assert.Equal(1.5, DeviceProfile.StartupDelayScale);
                Assert.Equal(0.5, DeviceProfile.IdleUnloadScale);
                DeviceProfile.Apply((DeviceClassSetting)99); // unknown: Auto
                Assert.Equal(DeviceClassSetting.Auto, DeviceProfile.Setting);
                Assert.Equal(DeviceClass.Standard, DeviceProfile.Current);
            }
            finally { DeviceProfile.Changed -= OnChanged; }
            DeviceProfile.Set(Strong with { LogicalCores = 2 }, DeviceClassSetting.Auto);
            Assert.Equal(DeviceClass.Light, DeviceProfile.Current);
        }
        finally { DeviceProfile.ResetForTests(); }
    }

    [Fact]
    public void DeviceClassSetting_IsSanitized()
    {
        var s = new AppSettings();
        Assert.Equal(DeviceClassSetting.Auto, s.Advanced.DeviceClass);
        s.Advanced.DeviceClass = (DeviceClassSetting)7;
        Assert.Equal(DeviceClassSetting.Auto, SettingsSanitizer.Sanitize(s).Advanced.DeviceClass);
        // Saved numbers never change.
        Assert.Equal(0, (int)DeviceClassSetting.Auto);
        Assert.Equal(1, (int)DeviceClassSetting.Standard);
        Assert.Equal(2, (int)DeviceClassSetting.Light);
    }
}
