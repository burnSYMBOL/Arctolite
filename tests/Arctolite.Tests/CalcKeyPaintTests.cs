using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

public class CalcKeyPaintTests
{
    [Fact]
    public void DefaultIsIosOrangeWithWhiteText()
    {
        Assert.Equal(CalcKeyColour.Orange, CalcKeyPaint.Default);
        var f = CalcKeyPaint.Fill(CalcKeyPaint.Default, null);
        Assert.Equal(new Rgb(0xFF, 0x9F, 0x0A), f);
        Assert.True(CalcKeyPaint.WhiteText(f!.Value));
    }

    [Fact]
    public void AccentMeansLive()
    {
        Assert.Null(CalcKeyPaint.Fill(CalcKeyColour.Accent, "#FF112233"));
    }

    [Fact]
    public void CustomUsesItsColourElseOrange()
    {
        Assert.Equal(new Rgb(0x11, 0x22, 0x33), CalcKeyPaint.Fill(CalcKeyColour.Custom, "#FF112233"));
        Assert.Equal(CalcKeyPaint.Orange, CalcKeyPaint.Fill(CalcKeyColour.Custom, null));
        Assert.Equal(CalcKeyPaint.Orange, CalcKeyPaint.Fill(CalcKeyColour.Custom, "nonsense"));
    }

    [Fact]
    public void VeryLightKeysGetBlackText()
    {
        Assert.False(CalcKeyPaint.WhiteText(new Rgb(0xFF, 0xD6, 0x0A))); // yellow
        Assert.False(CalcKeyPaint.WhiteText(new Rgb(0xFF, 0xFF, 0xFF)));
        Assert.True(CalcKeyPaint.WhiteText(new Rgb(0x0A, 0x84, 0xFF)));
    }

    sealed class OldSettings { public string? Memory { get; set; } public CalcKeyColour KeyColour { get; set; } = CalcKeyPaint.Default; }

    [Fact]
    public void A314SettingsFileReadsAsOrange()
    {
        // 3.3 – 3.14 had no KeyColour (operators were always the accent): the file reads as the new default, orange.
        var o = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var s = JsonSerializer.Deserialize<OldSettings>("{\"Memory\":\"2\"}", o)!;
        Assert.Equal(CalcKeyColour.Orange, s.KeyColour);
        Assert.Equal(CalcKeyColour.Accent, JsonSerializer.Deserialize<OldSettings>("{\"KeyColour\":\"Accent\"}", o)!.KeyColour);
    }
}
