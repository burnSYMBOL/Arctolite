using Arctolite.Core.Apps.Weather;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class WeatherSkyMotionTests
{
    [Fact]
    public void WindowsAnimationsOffAndBatteryDoNotFreezeTheSky()
    {
        // The 3.3 bug: Windows' "Animation effects" off, or simply running on battery, froze the sky.
        var tablet = new SkyMotionConditions { WindowsAnimations = false, OnAc = false, SaverMode = BatterySaver.Auto };
        var m = SkyMotionPolicy.Decide(tablet);
        Assert.True(m.Moving);
        Assert.Equal(SkyMotionPolicy.FullFps, m.Fps);
    }

    [Fact]
    public void BatterySaverLowersTheFrameRate()
    {
        var saver = SkyMotionPolicy.Decide(new SkyMotionConditions { WindowsSaverOn = true, OnAc = false });
        Assert.True(saver.Moving);
        Assert.Equal(SkyMotionPolicy.SaverFps, saver.Fps);
        // Windows' saver while plugged in (Auto): full speed.
        Assert.Equal(SkyMotionPolicy.FullFps, SkyMotionPolicy.Decide(new SkyMotionConditions { WindowsSaverOn = true, OnAc = true }).Fps);
        Assert.Equal(SkyMotionPolicy.SaverFps, SkyMotionPolicy.Decide(new SkyMotionConditions { SaverMode = BatterySaver.Always }).Fps);
        Assert.Equal(SkyMotionPolicy.FullFps, SkyMotionPolicy.Decide(new SkyMotionConditions { SaverMode = BatterySaver.Off, WindowsSaverOn = true, OnAc = false }).Fps);
        Assert.Equal(SkyMotionPolicy.SoftwareFps, SkyMotionPolicy.Decide(new SkyMotionConditions { SoftwareRendering = true }).Fps);
    }

    [Fact]
    public void OnlyArctolitesOwnSwitchesStopIt()
    {
        Assert.Equal(SkyMotionPolicy.SettingOffReason, SkyMotionPolicy.Decide(new SkyMotionConditions { MovingSky = false }).Reason);
        Assert.Equal(SkyMotionPolicy.ReduceMotionReason, SkyMotionPolicy.Decide(new SkyMotionConditions { ReduceMotion = true }).Reason);
        Assert.Equal(SkyMotionPolicy.AnimationsOffReason, SkyMotionPolicy.Decide(new SkyMotionConditions { AnimationsEnabled = false }).Reason);
        Assert.False(SkyMotionPolicy.Decide(new SkyMotionConditions { Showing = false }).Moving);
        Assert.False(SkyMotionPolicy.Decide(new SkyMotionConditions { ReduceMotion = true }).Moving);
        Assert.Contains("still because", SkyMotionPolicy.Decide(new SkyMotionConditions { MovingSky = false }).Describe());
        Assert.Contains("60", SkyMotionPolicy.Decide(new SkyMotionConditions()).Describe());
    }

    [Fact]
    public void BrighterSkiesGetDarkerCards()
    {
        double fogDay = SkyReadability.CardAlpha(new SkySpec(WeatherCodes.Visual(45), DayPart.Day, 0.5));
        double night = SkyReadability.CardAlpha(new SkySpec(WeatherCodes.Visual(0), DayPart.Night, -0.6));
        Assert.True(fogDay > night);
        Assert.InRange(night, 0.1, 0.3);
        Assert.InRange(fogDay, 0.25, 0.5);
    }

    static WeatherScene Scene(int code, DayPart part = DayPart.Day, double wind = 10) =>
        new(new SkySpec(WeatherCodes.Visual(code), part, part == DayPart.Night ? -0.6 : 0.5, wind, 270, part == DayPart.Night ? 0.6 : double.NaN), 1280, 860, seed: 5);

    [Fact]
    public void RainSplashesOnTheCardsTopEdges()
    {
        var rain = Scene(65);
        var f = new SkyFrame();
        rain.SetLedges(new[] { (200.0, 1080.0, 400.0) });
        bool ledgeSplash = false;
        for (int i = 0; i < 90 && !ledgeSplash; i++)
        {
            rain.Step(1 / 60.0);
            rain.Draw(f);
            // A splash's droplets sit just above the ledge, between its ends.
            ledgeSplash = f.Shapes.Any(s => s.Kind == ShapeKind.Disc && s.Y is > 380 and <= 400.5 && s.X is > 190 and < 1090);
        }
        Assert.True(ledgeSplash);
        Assert.InRange(rain.SplashCount, 1, WeatherScene.MaxSplashes);
    }

    [Fact]
    public void ScrollingMovesNearLayersMoreThanFarOnes()
    {
        var a = Scene(2);
        var b = Scene(2);
        b.Parallax = 400;
        var fa = new SkyFrame();
        var fb = new SkyFrame();
        a.Draw(fa);
        b.Draw(fb);
        // Clouds are groups (sprites): near layers (later groups) move further up than far ones.
        var ga = fa.Shapes.Where(s => s.Kind == ShapeKind.GroupStart && s.Y2 != 1).ToList();
        var gb = fb.Shapes.Where(s => s.Kind == ShapeKind.GroupStart && s.Y2 != 1).ToList();
        Assert.Equal(ga.Count, gb.Count);
        Assert.True(ga.Count > 2);
        var shifts = ga.Zip(gb, (x, y) => x.Y - y.Y).ToList();
        Assert.All(shifts, d => Assert.True(d > 0));
        Assert.True(shifts[^1] > shifts[0]);
    }

    [Fact]
    public void BackdropComesFirstAndGroupsAreBalanced()
    {
        var f = new SkyFrame();
        foreach (var code in new[] { 0, 2, 3, 45, 63, 75, 95 })
        {
            var sc = Scene(code);
            sc.Step(0.5);
            sc.Draw(f);
            Assert.Equal(ShapeKind.GroupStart, f.Shapes[0].Kind);
            Assert.Equal(1, f.Shapes[0].Y2);
            int depth = 0;
            foreach (var s in f.Shapes)
            {
                if (s.Kind == ShapeKind.GroupStart) { depth++; Assert.Equal(1, depth); }
                if (s.Kind == ShapeKind.GroupEnd) depth--;
            }
            Assert.Equal(0, depth);
        }
        // The backdrop keeps its id while nothing scrolls (a renderer reuses it) and gets a new one when it does.
        var c = Scene(0);
        c.Draw(f);
        double id = f.Shapes[0].X2;
        c.Step(0.2);
        c.Draw(f);
        Assert.Equal(id, f.Shapes[0].X2);
        c.Parallax = 30;
        c.Draw(f);
        Assert.NotEqual(id, f.Shapes[0].X2);
    }

    [Fact]
    public void GustsComeAndGoInAWindyScene()
    {
        var calm = Scene(63, wind: 5);
        var gale = Scene(63, wind: 60);
        double calmMax = 0, galeMax = 0, galeMin = double.MaxValue;
        for (int i = 0; i < 60 * 30; i++)
        {
            calm.Step(1 / 60.0); gale.Step(1 / 60.0);
            calmMax = Math.Max(calmMax, calm.Gust);
            galeMax = Math.Max(galeMax, gale.Gust);
            galeMin = Math.Min(galeMin, gale.Gust);
        }
        Assert.Equal(1, calmMax, 3);
        Assert.True(galeMax > 1.6);
        Assert.Equal(1, galeMin, 3);
    }

    [Fact]
    public void HeavierPrecipitationHasMoreAndBiggerDrops()
    {
        Assert.True(Scene(65).DropCount > Scene(61).DropCount * 1.5);
        Assert.True(Scene(75).FlakeCount > Scene(71).FlakeCount * 1.5);
        Assert.InRange(Scene(65).DropCount, 1, WeatherScene.MaxDrops);
        Assert.InRange(Scene(75).FlakeCount, 1, WeatherScene.MaxFlakes);
    }
}
