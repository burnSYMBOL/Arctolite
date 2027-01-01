using Arctolite.Core.Apps.Maps;
using Xunit;

namespace Arctolite.Tests;

public class MapsDarkMapTests
{
    [Theory]
    [InlineData("https://www.google.com/maps/@48.8583701,2.2944813,17z")]
    [InlineData("https://www.google.com/maps/@48.8583701,2.2944813,17z/data=!5m1!1e4")] // terrain
    [InlineData("https://www.google.com/maps/place/Eiffel+Tower/@48.8583701,2.2944813,17z/data=!3m1!4b1!4m6!3m5!1s0x47e66e2964e34e2d:0x8ddca9ee380ef7e0!8m2!3d48.8583701!4d2.2944813")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&basemap=roadmap")]
    public void MapsAreNotImagery(string url) => Assert.False(MapsDarkMap.IsImagery(url));

    [Theory]
    [InlineData("https://www.google.com/maps/@48.8583701,2.2944813,1234m/data=!3m1!1e3")] // satellite
    [InlineData("https://www.google.com/maps/@48.8583701,2.2944813,512m")]
    [InlineData("https://www.google.com/maps/@48.8583701,2.2944813,3a,75y,90t/data=!3m6!1e1")] // Street View
    [InlineData("https://www.google.com/maps/place/X/@48.85,2.29,3a,75y,90t/data=!3m8!1e2!3m6")] // photos
    [InlineData("https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=48.85,2.29")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&basemap=satellite")]
    public void ImageryIsDetected(string url) => Assert.True(MapsDarkMap.IsImagery(url));

    [Fact]
    public void OnlyInDarkGoogleWithTheSettingOn()
    {
        const string map = "https://www.google.com/maps/@1,2,10z";
        Assert.True(MapsDarkMap.Applies(true, true, false, map));
        Assert.False(MapsDarkMap.Applies(false, true, false, map));
        Assert.False(MapsDarkMap.Applies(true, false, false, map));
        Assert.False(MapsDarkMap.Applies(true, true, true, map)); // OpenStreetMap has a real dark style
        Assert.False(MapsDarkMap.Applies(true, true, false, "https://www.google.com/maps/@1,2,3a,75y"));
        Assert.False(MapsDarkMap.IsImagery(null));
    }

    [Fact]
    public void ScriptCarriesTheStateFilterAndPattern()
    {
        var on = MapsDarkMap.Script(true);
        Assert.Contains("let on = true;", on);
        Assert.Contains(MapsDarkMap.Filter, on);
        Assert.Contains("#scene", on);
        Assert.Contains("let on = false;", MapsDarkMap.Script(false));
        Assert.Contains("!1e3", on);
        Assert.Equal("window.__arctoliteDarkMap && window.__arctoliteDarkMap(true);", MapsDarkMap.SetScript(true));
    }
}
