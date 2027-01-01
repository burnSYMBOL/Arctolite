using Arctolite.Core.Apps.Weather;

namespace Arctolite.Tests;

public class WeatherSceneTests
{
    [Theory]
    [InlineData(0, PrecipKind.None, false)]
    [InlineData(3, PrecipKind.None, false)]
    [InlineData(45, PrecipKind.None, false)]
    [InlineData(53, PrecipKind.Drizzle, false)]
    [InlineData(63, PrecipKind.Rain, false)]
    [InlineData(67, PrecipKind.Sleet, false)]
    [InlineData(75, PrecipKind.Snow, false)]
    [InlineData(82, PrecipKind.Rain, false)]
    [InlineData(86, PrecipKind.Snow, false)]
    [InlineData(95, PrecipKind.Rain, true)]
    [InlineData(99, PrecipKind.Hail, true)]
    public void CodesMapToWhatFalls(int code, PrecipKind kind, bool thunder)
    {
        var v = WeatherCodes.Visual(code);
        Assert.Equal(kind, v.Precip);
        Assert.Equal(thunder, v.Thunder);
    }

    [Fact]
    public void IntensityAndCloudFollowTheCodeAndMeasurements()
    {
        Assert.True(WeatherCodes.Visual(65).Intensity > WeatherCodes.Visual(63).Intensity);
        Assert.True(WeatherCodes.Visual(63).Intensity > WeatherCodes.Visual(61).Intensity);
        Assert.True(WeatherCodes.Visual(45).Fog > 0.5);
        Assert.True(WeatherCodes.Visual(0).Cloud < 0.15);
        Assert.True(WeatherCodes.Visual(3).Cloud > 0.75);
        // Cloud cover refines within the code's range: "partly cloudy" at 70 % is cloudier than at 35 %.
        Assert.True(WeatherCodes.Visual(2, 70).Cloud > WeatherCodes.Visual(2, 35).Cloud);
        // …but can't turn "clear" overcast.
        Assert.True(WeatherCodes.Visual(0, 90).Cloud <= 0.12);
        // A measured downpour makes light rain heavier.
        Assert.True(WeatherCodes.Visual(61, 100, 12).Intensity > WeatherCodes.Visual(61, 100, 0.2).Intensity);
        Assert.True(WeatherCodes.Visual(56).Freezing);
    }

    [Fact]
    public void DayPartsFromSunriseAndSunset()
    {
        var d = new DateTime(2026, 6, 1);
        DateTime rise = d.AddHours(5.5), set = d.AddHours(21);
        Assert.Equal(DayPart.Dawn, SkyClock.Of(d.AddHours(5.2), rise, set, false).Part);
        Assert.Equal(DayPart.Day, SkyClock.Of(d.AddHours(13), rise, set, true).Part);
        Assert.Equal(DayPart.Dusk, SkyClock.Of(d.AddHours(21.3), rise, set, false).Part);
        Assert.Equal(DayPart.Night, SkyClock.Of(d.AddHours(1), rise, set, false).Part);
        Assert.Equal(DayPart.Night, SkyClock.Of(d.AddHours(23.5), rise, set, false).Part);
        Assert.True(SkyClock.Of(d.AddHours(13.25), rise, set, true).SunHeight > 0.95);
        Assert.True(SkyClock.Of(d.AddHours(1), rise, set, false).SunHeight < -0.5);
        // Unknown sunrise (polar day/night): is_day decides.
        Assert.Equal(DayPart.Day, SkyClock.Of(d, null, null, true).Part);
        Assert.Equal(DayPart.Night, SkyClock.Of(d, null, null, false).Part);
    }

    static WeatherScene Scene(int code, DayPart part, double sun, double cloud = double.NaN, double wind = 10, double windFrom = 270) =>
        new(new SkySpec(WeatherCodes.Visual(code, cloud), part, sun, wind, windFrom, part == DayPart.Night ? 0.6 : double.NaN), 1280, 800, seed: 3);

    [Fact]
    public void ParticlesMatchTheConditionsAndStayCapped()
    {
        var clear = Scene(0, DayPart.Day, 0.7);
        Assert.Equal(0, clear.DropCount);
        Assert.Equal(0, clear.FlakeCount);
        Assert.Equal(0, clear.StarCount);
        var rain = Scene(65, DayPart.Day, 0.5);
        Assert.InRange(rain.DropCount, 200, WeatherScene.MaxDrops);
        Assert.True(Scene(61, DayPart.Day, 0.5).DropCount < rain.DropCount);
        var snow = Scene(75, DayPart.Day, 0.5);
        Assert.InRange(snow.FlakeCount, 150, WeatherScene.MaxFlakes);
        Assert.Equal(0, snow.DropCount);
        var night = Scene(0, DayPart.Night, -0.7);
        Assert.InRange(night.StarCount, 50, WeatherScene.MaxStars);
        Assert.Equal(0, Scene(3, DayPart.Night, -0.7).StarCount);
        Assert.True(Scene(3, DayPart.Day, 0.5).CloudCount > Scene(1, DayPart.Day, 0.5).CloudCount);
        for (int i = 0; i < 600; i++) rain.Step(1 / 30.0);
        Assert.InRange(rain.DropCount, 200, WeatherScene.MaxDrops);
    }

    [Fact]
    public void ShootingStarsOnlyOnClearNights()
    {
        var clear = Scene(0, DayPart.Night, -0.7);
        bool seen = false;
        for (int i = 0; i < 30 * 40 && !seen; i++) { clear.Step(1 / 30.0); seen |= clear.MeteorActive; }
        Assert.True(seen);
        foreach (var other in new[] { Scene(3, DayPart.Night, -0.7), Scene(0, DayPart.Day, 0.7), Scene(63, DayPart.Night, -0.7) })
        {
            for (int i = 0; i < 30 * 40; i++) { other.Step(1 / 30.0); Assert.False(other.MeteorActive); }
        }
    }

    [Fact]
    public void LightningOnlyInThunderstorms()
    {
        var storm = Scene(95, DayPart.Day, 0.5);
        var f = new SkyFrame();
        bool flashed = false, bolt = false;
        for (int i = 0; i < 30 * 20; i++)
        {
            storm.Step(1 / 30.0);
            storm.Draw(f);
            flashed |= f.Flash > 0.2;
            bolt |= f.Shapes.Any(s => s.Kind == ShapeKind.Bolt) && f.Bolt.Count > 2;
        }
        Assert.True(flashed && bolt);
        var rain = Scene(65, DayPart.Day, 0.5);
        for (int i = 0; i < 30 * 20; i++) { rain.Step(1 / 30.0); rain.Draw(f); Assert.Equal(0, f.Flash); }
    }

    [Fact]
    public void WindSlantsTheRain()
    {
        var f = new SkyFrame();
        var eastward = Scene(63, DayPart.Day, 0.5, wind: 40, windFrom: 270); // from the west: blows to the right
        eastward.Draw(f);
        var drops = f.Shapes.Where(s => s.Kind == ShapeKind.Line).ToList();
        Assert.NotEmpty(drops);
        // Each streak's head (X,Y) is right of its tail (X2,Y2).
        Assert.True(drops.Average(s => s.X - s.X2) > 1);
        var westward = Scene(63, DayPart.Day, 0.5, wind: 40, windFrom: 90);
        westward.Draw(f);
        Assert.True(f.Shapes.Where(s => s.Kind == ShapeKind.Line).Average(s => s.X - s.X2) < -1);
    }

    [Fact]
    public void SkyColoursFollowTimeAndWeather()
    {
        var day = SkyPalette.Gradient(new SkySpec(WeatherCodes.Visual(0), DayPart.Day, 0.8));
        var night = SkyPalette.Gradient(new SkySpec(WeatherCodes.Visual(0), DayPart.Night, -0.8));
        var storm = SkyPalette.Gradient(new SkySpec(WeatherCodes.Visual(95), DayPart.Day, 0.5));
        Assert.True(SkyPalette.Luma(day.Top) > SkyPalette.Luma(night.Top) + 0.2);
        Assert.True(SkyPalette.Luma(storm.Mid) < SkyPalette.Luma(day.Mid));
        // Blue sky by day: blue beats red.
        Assert.True((day.Mid & 0xFF) > ((day.Mid >> 16) & 0xFF));
        // Dusk glows warm near the horizon.
        var dusk = SkyPalette.Gradient(new SkySpec(WeatherCodes.Visual(0), DayPart.Dusk, 0.0));
        Assert.True(((dusk.Bottom >> 16) & 0xFF) > (dusk.Bottom & 0xFF));
        // Brighter skies get a stronger scrim behind the white text.
        Assert.True(SkyPalette.ScrimAlpha(new SkySpec(WeatherCodes.Visual(45), DayPart.Day, 0.6)) >
                    SkyPalette.ScrimAlpha(new SkySpec(WeatherCodes.Visual(0), DayPart.Night, -0.6)));
    }

    [Fact]
    public void SpecFromAForecast()
    {
        var f = new Forecast { Code = 61, IsDay = false, CloudCover = 100, PrecipNow = 1.2, WindSpeed = 20, WindDirection = 200,
            LocalNow = new DateTime(2026, 12, 5, 23, 0, 0) };
        f.Days.Add(new DayPoint(new DateTime(2026, 12, 5), 61, 8, 2, 80, 4, 1, new DateTime(2026, 12, 5, 7, 50, 0), new DateTime(2026, 12, 5, 16, 0, 0), 25));
        var s = WeatherSky.For(f, 51.5, new DateTime(2026, 12, 5, 23, 0, 0, DateTimeKind.Utc));
        Assert.Equal(DayPart.Night, s.Part);
        Assert.Equal(PrecipKind.Rain, s.Weather.Precip);
        Assert.InRange(s.MoonIllumination, 0, 1);
        Assert.False(s.Southern);
    }
}
