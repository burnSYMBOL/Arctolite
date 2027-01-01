using Arctolite.Core.Apps.Browser;

namespace Arctolite.Tests;

public class TampermonkeyScriptsTests
{
    [Fact]
    public void Official_AreAdGuardReleaseLinks()
    {
        Assert.Equal(2, TampermonkeyScripts.Official.Count);
        Assert.Contains(TampermonkeyScripts.Official, s => s.InstallUrl == "https://userscripts.adtidy.org/release/adguard-extra/1.0/adguard-extra.user.js");
        Assert.Contains(TampermonkeyScripts.Official, s => s.InstallUrl == "https://userscripts.adtidy.org/release/popup-blocker/2.5/popupblocker.user.js");
        foreach (var s in TampermonkeyScripts.Official)
        {
            var u = new Uri(s.InstallUrl);
            Assert.Equal("https", u.Scheme);
            Assert.Equal("userscripts.adtidy.org", u.Host);
            Assert.EndsWith(".user.js", u.AbsolutePath);
            Assert.Contains("/release/", u.AbsolutePath);
        }
        Assert.Contains(KnownExtensions.Suggested, x => x.Id == TampermonkeyScripts.TampermonkeyStoreId);
    }

    [Fact]
    public void IsOfficial_OnlyExactLinks()
    {
        Assert.True(TampermonkeyScripts.IsOfficial("https://userscripts.adtidy.org/release/adguard-extra/1.0/adguard-extra.user.js"));
        Assert.False(TampermonkeyScripts.IsOfficial("http://userscripts.adtidy.org/release/adguard-extra/1.0/adguard-extra.user.js"));
        Assert.False(TampermonkeyScripts.IsOfficial("https://userscripts.adtidy.org/beta/adguard-extra/1.0/adguard-extra.user.js"));
        Assert.False(TampermonkeyScripts.IsOfficial("https://userscripts.adtidy.org.evil.com/release/adguard-extra/1.0/adguard-extra.user.js"));
        Assert.False(TampermonkeyScripts.IsOfficial("https://userscripts.adtidy.org/release/popup-blocker/2.5/popupblocker.user.js?x=1"));
        Assert.False(TampermonkeyScripts.IsOfficial(null));
    }

    [Theory]
    [InlineData(false, false, TampermonkeyScripts.Step.InstallTampermonkey)]
    [InlineData(false, true, TampermonkeyScripts.Step.InstallTampermonkey)]
    [InlineData(true, false, TampermonkeyScripts.Step.EnableTampermonkey)]
    [InlineData(true, true, TampermonkeyScripts.Step.OpenScript)]
    public void NextStep(bool installed, bool enabled, TampermonkeyScripts.Step expected) =>
        Assert.Equal(expected, TampermonkeyScripts.NextStep(installed, enabled));

    [Fact]
    public void Find_ByStoreIdThenName()
    {
        var list = new List<(string, string, string?)>
        {
            ("aaaa", "Dark Reader", "eimadpbcbfnmbkopoojfekhnkhdbieeh"),
            ("bbbb", "Tampermonkey", null),
            ("cccc", "Tamper monkey (store)", "dhdgffkkebhmkfjojejmpbldmpobfkfo"),
        };
        Assert.Equal(2, TampermonkeyScripts.Find(list)); // the store copy wins over a name match
        list.RemoveAt(2);
        Assert.Equal(1, TampermonkeyScripts.Find(list));
        Assert.Equal(-1, TampermonkeyScripts.Find(new List<(string, string, string?)> { ("x", "Violentmonkey", null) }));
        Assert.Equal(0, TampermonkeyScripts.Find(new List<(string, string, string?)> { ("dhdgffkkebhmkfjojejmpbldmpobfkfo", "", null) }));
    }

    [Fact]
    public void Pages()
    {
        Assert.True(TampermonkeyScripts.IsInstallPage("chrome-extension://abcd/ask.html?aid=1", "abcd"));
        Assert.True(TampermonkeyScripts.IsInstallPage("CHROME-EXTENSION://ABCD/ask.html", "abcd"));
        Assert.False(TampermonkeyScripts.IsInstallPage("chrome-extension://abcd/options.html", "abcd"));
        Assert.False(TampermonkeyScripts.IsInstallPage("chrome-extension://other/ask.html", "abcd"));
        Assert.False(TampermonkeyScripts.IsInstallPage("chrome-extension://abcd/ask.html", ""));
        Assert.False(TampermonkeyScripts.IsInstallPage(null, "abcd"));
        Assert.Equal("chrome-extension://abcd/options.html#nav=utils", TampermonkeyScripts.UtilitiesPage("abcd"));
    }

    [Theory]
    [InlineData("""{"result":{"type":"string","value":"ok"}}""", TampermonkeyScripts.UserScriptsApi.Available)]
    [InlineData("""{"result":{"type":"string","value":"missing"}}""", TampermonkeyScripts.UserScriptsApi.Unavailable)]
    [InlineData("""{"result":{"type":"string","value":"blocked"}}""", TampermonkeyScripts.UserScriptsApi.Unavailable)]
    [InlineData("""{"result":{"type":"string","value":"ok"},"exceptionDetails":{}}""", TampermonkeyScripts.UserScriptsApi.Unknown)]
    [InlineData("""{"result":{"type":"undefined"}}""", TampermonkeyScripts.UserScriptsApi.Unknown)]
    [InlineData("not json", TampermonkeyScripts.UserScriptsApi.Unknown)]
    [InlineData("", TampermonkeyScripts.UserScriptsApi.Unknown)]
    [InlineData(null, TampermonkeyScripts.UserScriptsApi.Unknown)]
    public void ParseProbe(string? json, TampermonkeyScripts.UserScriptsApi expected) =>
        Assert.Equal(expected, TampermonkeyScripts.ParseProbe(json));
}
