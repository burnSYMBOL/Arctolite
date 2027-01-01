using Arctolite.Core.Apps.Translate;
using Xunit;

namespace Arctolite.Tests;

public class TranslateDefaultsTests
{
    [Fact]
    public void NewTargetIsEnglish() => Assert.Equal("en", TranslateDefaults.NewTarget());

    [Fact]
    public void Untouched314DefaultMovesToEnglish() =>
        Assert.True(TranslateDefaults.MoveToEnglish("auto", "es", new[] { "fr" }, "en"));

    [Theory]
    [InlineData("auto", "es", "es", "en")]   // Spanish was picked
    [InlineData("auto", "fr", "", "en")]     // another target was picked
    [InlineData("en", "es", "", "en")]       // English source: keep Spanish
    [InlineData("auto", "es", "", "de")]     // German Windows: 3.14 default was English already, so Spanish was chosen
    [InlineData("auto", "en", "", "de")]
    public void RealChoicesStay(string from, string to, string recent, string home) =>
        Assert.False(TranslateDefaults.MoveToEnglish(from, to, recent.Length == 0 ? Array.Empty<string>() : new[] { recent }, home));
}
