using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class BrowserDarkPagesTests
{
    [Fact]
    public void DarkReader_FoundByStoreIdEngineIdOrName()
    {
        Assert.True(DarkPages.IsDarkReader("abc", "Something", DarkPages.DarkReaderStoreId));
        Assert.True(DarkPages.IsDarkReader(DarkPages.DarkReaderStoreId, "", null));
        Assert.True(DarkPages.IsDarkReader("unpackedid", "Dark Reader", null));
        Assert.True(DarkPages.IsDarkReader("unpackedid", "dark-reader", null));
        Assert.False(DarkPages.IsDarkReader("x", "Night Eye", null));
        Assert.False(DarkPages.IsDarkReader(null, null, null));
    }

    [Fact]
    public void Suggested_NotOfferedAgainWhenInstalledAnotherWay()
    {
        var installed = new[] { ("pathhashid", "Dark Reader", (string?)null) };
        Assert.True(DarkPages.IsInstalled(DarkPages.DarkReaderStoreId, "Dark Reader", installed));
        Assert.False(DarkPages.IsInstalled("ddkjiahejlhfcafbddmgiahcphecmpfh", "uBlock Origin Lite", installed));
        Assert.False(DarkPages.IsInstalled("x", "", new[] { ("y", "", (string?)null) }));
    }

    [Fact]
    public void BuiltIn_StandsAsideForDarkReader()
    {
        Assert.True(DarkPages.BuiltInActive(true, false));
        Assert.False(DarkPages.BuiltInActive(true, true));
        Assert.False(DarkPages.BuiltInActive(false, false));
    }

    [Fact]
    public void SettingsPage_OptionsThenPopupThenDefault()
    {
        Assert.Equal("ui/options.html", DarkPages.SettingsPage("/ui/options.html", "ui/popup/index.html"));
        Assert.Equal("ui/popup/index.html", DarkPages.SettingsPage(null, "/ui/popup/index.html"));
        Assert.Equal(DarkPages.DarkReaderPopup, DarkPages.SettingsPage(null, null));
    }

    [Fact]
    public void DarkPages_OffByDefault_AndOldDefaultMigratedOnce()
    {
        Assert.False(new BrowserSettings().DarkPages);
        var old = new BrowserSettings { DarkPages = true }; // a setup from before 3.6
        SettingsSanitizer.MigrateDarkPages(old);
        Assert.False(old.DarkPages);
        Assert.True(old.DarkPagesOffMigrated);
        old.DarkPages = true; // turned back on with the moon button
        SettingsSanitizer.MigrateDarkPages(old);
        Assert.True(old.DarkPages);
        var s = SettingsSanitizer.Sanitize(new AppSettings { Browser = new BrowserSettings { DarkPages = true } });
        Assert.False(s.Browser.DarkPages);
    }

    [Fact]
    public void Scheme_FollowsLookOnlyWhileBuiltInIsInEffect()
    {
        Assert.Equal("dark", DarkPages.Scheme(true, false, lookDark: true));
        Assert.Equal("light", DarkPages.Scheme(true, false, lookDark: false));
        Assert.Null(DarkPages.Scheme(true, true, lookDark: true));
        Assert.Null(DarkPages.Scheme(false, false, lookDark: true));
    }

    [Fact]
    public void EmulatedMedia_SetsOrClearsPrefersColorScheme()
    {
        using var on = System.Text.Json.JsonDocument.Parse(DarkPages.EmulatedMediaParams("dark"));
        var f = on.RootElement.GetProperty("features")[0];
        Assert.Equal("prefers-color-scheme", f.GetProperty("name").GetString());
        Assert.Equal("dark", f.GetProperty("value").GetString());
        using var off = System.Text.Json.JsonDocument.Parse(DarkPages.EmulatedMediaParams(null));
        Assert.Equal(0, off.RootElement.GetProperty("features").GetArrayLength());
    }
}
