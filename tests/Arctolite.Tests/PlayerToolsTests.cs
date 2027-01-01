using Arctolite.Core.Apps.Player;

namespace Arctolite.Tests;

public class PlayerToolsTests
{
    [Fact]
    public void ABLoop_SetsAThenBThenClears()
    {
        var ab = new ABLoop();
        Assert.Equal(ABStep.SetA, ab.Next(10_000));
        Assert.False(ab.IsActive);
        Assert.Null(ab.JumpFor(50_000));
        Assert.Equal(ABStep.SetB, ab.Next(20_000));
        Assert.True(ab.IsActive);
        Assert.Null(ab.JumpFor(19_999));
        Assert.Equal(10_000, ab.JumpFor(20_000));
        Assert.Equal(ABStep.Cleared, ab.Next(30_000));
        Assert.Null(ab.A);
    }

    [Fact]
    public void ABLoop_SwapsBackwardsAndRejectsTinyLoops()
    {
        var ab = new ABLoop();
        ab.SetA(20_000);
        Assert.True(ab.SetB(5_000));
        Assert.Equal(5_000, ab.A);
        Assert.Equal(20_000, ab.B);
        ab.Clear();
        ab.SetA(1000);
        Assert.Equal(ABStep.TooShort, ab.Next(1100));
        Assert.Null(ab.B);
        ab.SetB(9000);
        ab.SetA(10_000); // a new A past B drops B
        Assert.Null(ab.B);
    }

    [Fact]
    public void Rates_StepAndClampToFourTimes()
    {
        Assert.Equal(1.25f, PlaybackRates.Step(1f, 1));
        Assert.Equal(4f, PlaybackRates.Step(3f, 1));
        Assert.Equal(4f, PlaybackRates.Step(4f, 1));
        Assert.Equal(0.25f, PlaybackRates.Step(0.25f, -1));
        Assert.Equal(0.75f, PlaybackRates.Step(0.8f, -1));
        Assert.Equal(4f, PlaybackRates.Clamp(9f));
        Assert.Equal(1f, PlaybackRates.Clamp(float.NaN));
    }

    [Fact]
    public void FrameStep_UsesFpsOrFallsBack()
    {
        Assert.Equal(42, FrameStep.FrameMs(23.976));
        Assert.Equal(40, FrameStep.FrameMs(0));
        Assert.Equal(17, FrameStep.FrameMs(60));
        Assert.Equal(0, FrameStep.BackTarget(10, 25));
        Assert.Equal(960, FrameStep.BackTarget(1000, 25));
    }

    [Fact]
    public void ScreenshotNames_AreUniqueAndSafe()
    {
        var taken = new HashSet<string>();
        string Name() { var p = ScreenshotNames.For(Path.Combine("v", "My Film.mkv"), 3_723_000, "pics", taken.Contains); taken.Add(p); return Path.GetFileName(p); }
        Assert.Equal("My Film 1-02-03.png", Name());
        Assert.EndsWith("(2).png", Name());
        Assert.Equal("Clip 0-05.png", Path.GetFileName(ScreenshotNames.For("/x/Clip.mp4", 5_400, "/pics", _ => false)));
    }
}
