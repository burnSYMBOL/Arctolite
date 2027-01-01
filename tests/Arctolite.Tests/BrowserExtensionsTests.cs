using System.Text;
using Arctolite.Core.Apps.Browser;

namespace Arctolite.Tests;

public class BrowserExtensionsTests
{
    [Fact]
    public void Index_OldFilesDefaultToAllowedInPrivateAndEnabled()
    {
        // extensions.json written before 3.19: only Id, Folder, StoreId, Edge.
        var list = ExtensionIndex.Parse("""[{"Id":"abc","Folder":"C:\\x\\abc","StoreId":"abc","Edge":false}]""");
        Assert.Single(list);
        Assert.True(list[0].AllowPrivate);
        Assert.True(list[0].Enabled);
        var round = ExtensionIndex.Parse(ExtensionIndex.Serialize(list));
        Assert.Equal("C:\\x\\abc", round[0].Folder);
        Assert.Empty(ExtensionIndex.Parse("not json"));
        Assert.Empty(ExtensionIndex.Parse(null));
    }

    [Fact]
    public void PrivateFolders_OnlyEnabledAllowedWithAFolder()
    {
        var list = new List<ExtensionIndexEntry>
        {
            new() { Id = "a", Folder = "A" },
            new() { Id = "b", Folder = "B", AllowPrivate = false },
            new() { Id = "c", Folder = "C", Enabled = false },
            new() { Id = "d", Folder = "" },
            new() { Id = "e", Folder = "a" }, // same folder, other case
            new() { Id = "f", Folder = "Gone" },
        };
        var folders = ExtensionIndex.PrivateFolders(list, f => f != "Gone");
        Assert.Equal(new[] { "A" }, folders);
        Assert.True(ExtensionIndex.UseThrowawayProfile(list, f => f != "Gone"));
        Assert.False(ExtensionIndex.UseThrowawayProfile(list.Where(x => x.Id is "b" or "c" or "d").ToList()));
    }

    [Fact]
    public void AllowPrivate_Toggle()
    {
        var list = new List<ExtensionIndexEntry> { new() { Id = "a", Folder = "A" } };
        Assert.True(ExtensionIndex.AllowsPrivate(list, "a"));
        Assert.True(ExtensionIndex.Set(list, "a", allowPrivate: false));
        Assert.False(ExtensionIndex.AllowsPrivate(list, "a"));
        Assert.False(ExtensionIndex.Set(list, "zz", allowPrivate: true));
        Assert.False(ExtensionIndex.AllowsPrivate(list, "zz"));
        Assert.True(ExtensionIndex.Set(list, "a", enabled: false));
        Assert.False(list[0].Enabled);
        Assert.False(list[0].AllowPrivate); // untouched
    }

    [Theory]
    [InlineData("https://chromewebstore.google.com/detail/bitwarden-password-manager/nngceckbapebfimnlniiiahkandclblb", "nngceckbapebfimnlniiiahkandclblb", false)]
    [InlineData("https://chromewebstore.google.com/detail/icloud-passwords/pejdijmoenmkgeppbflobdenhhabjlaj?hl=en", "pejdijmoenmkgeppbflobdenhhabjlaj", false)]
    [InlineData("https://microsoftedge.microsoft.com/addons/detail/bitwarden/jbkfoedolllekgbhcbcoahefnbanhhlh", "jbkfoedolllekgbhcbcoahefnbanhhlh", true)]
    [InlineData("  nngceckbapebfimnlniiiahkandclblb ", "nngceckbapebfimnlniiiahkandclblb", false)]
    public void StoreLinks_Parse(string text, string id, bool edge)
    {
        var p = StoreLinks.Parse(text);
        Assert.NotNull(p);
        Assert.Equal(id, p!.Value.id);
        Assert.Equal(edge, p.Value.edge);
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("nngceckbapebfimnlniiiahkandclblbb")] // 33 letters
    [InlineData("")]
    [InlineData(null)]
    public void StoreLinks_RejectsNonIds(string? text) => Assert.Null(StoreLinks.Parse(text));

    [Fact]
    public void Suggested_HasBothPasswordManagers_AndValidIds()
    {
        Assert.Contains(KnownExtensions.Suggested, s => s.Id == KnownExtensions.BitwardenId);
        Assert.Contains(KnownExtensions.Suggested, s => s.Id == KnownExtensions.ICloudPasswordsId);
        foreach (var s in KnownExtensions.Suggested) Assert.Equal(s.Id, StoreLinks.Parse(s.Id)?.id);
        Assert.Equal(KnownExtensions.Suggested.Count, KnownExtensions.Suggested.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void PasswordManager_FoundByStoreIdEngineIdOrName()
    {
        Assert.Equal(PasswordManagerKind.Bitwarden, KnownExtensions.PasswordManager("x", "y", KnownExtensions.BitwardenId));
        Assert.Equal(PasswordManagerKind.ICloudPasswords, KnownExtensions.PasswordManager(KnownExtensions.ICloudPasswordsId, "", null));
        Assert.Equal(PasswordManagerKind.Bitwarden, KnownExtensions.PasswordManager("unpacked", "Bitwarden Password Manager", null));
        Assert.Equal(PasswordManagerKind.ICloudPasswords, KnownExtensions.PasswordManager("unpacked", "iCloud Passwords", null));
        Assert.Equal(PasswordManagerKind.None, KnownExtensions.PasswordManager("x", "Dark Reader", null));
    }

    [Fact]
    public void PrivateProfiles_NamesAreFreshAndRecognised()
    {
        var a = PrivateProfiles.NewName(Guid.NewGuid());
        var b = PrivateProfiles.NewName(Guid.NewGuid());
        Assert.NotEqual(a, b);
        Assert.True(PrivateProfiles.IsOurs(a));
        Assert.True(PrivateProfiles.IsOurs(a.ToLowerInvariant()));
        Assert.True(a.Length <= 64);
        Assert.False(PrivateProfiles.IsOurs("Default"));
        Assert.False(PrivateProfiles.IsOurs("ArctolitePrivate-"));
        Assert.False(PrivateProfiles.IsOurs("ArctolitePrivate-../x"));
        Assert.False(PrivateProfiles.IsOurs(null));
    }

    [Fact]
    public void Manifest_NativeMessagingAndShortcuts()
    {
        const string icloud = """{"permissions":["storage","nativeMessaging"]}""";
        const string bitwarden = """
            {"optional_permissions":["nativeMessaging"],"permissions":["tabs"],
             "commands":{"_execute_action":{"suggested_key":{"default":"Ctrl+Shift+Y","linux":"Ctrl+Shift+U"}},
                         "autofill_login":{"suggested_key":{"default":"Ctrl+Shift+L"}},
                         "autofill_card":{"description":"x"},
                         "generate_password":{"suggested_key":{"default":"Ctrl+Shift+9"}}}}
            """;
        Assert.True(ExtensionManifest.DeclaresNativeMessaging(icloud));
        Assert.False(ExtensionManifest.DeclaresNativeMessaging(bitwarden)); // optional only: not bridged
        Assert.False(ExtensionManifest.DeclaresNativeMessaging("{"));
        var keys = ExtensionManifest.Shortcuts(bitwarden);
        Assert.Equal(3, keys.Count);
        var fill = keys.Single(k => k.Command == "autofill_login");
        Assert.True(fill.Ctrl && fill.Shift && !fill.Alt);
        Assert.Equal("L", fill.Key);
        Assert.Equal("9", keys.Single(k => k.Command == "generate_password").Key);
        Assert.True(ExtensionManifest.OpensPanel("autofill_login", PasswordManagerKind.Bitwarden));
        Assert.True(ExtensionManifest.OpensPanel("_execute_action", PasswordManagerKind.None));
        Assert.False(ExtensionManifest.OpensPanel("autofill_login", PasswordManagerKind.None));
        Assert.False(ExtensionManifest.OpensPanel("generate_password", PasswordManagerKind.Bitwarden));
    }

    [Theory]
    [InlineData("Shift+L")]      // needs Ctrl or Alt
    [InlineData("Ctrl+L+K")]     // two keys
    [InlineData("Ctrl+")]
    [InlineData(null)]
    public void Shortcut_RejectsInvalid(string? text) => Assert.Null(ExtensionManifest.ParseShortcut("x", text));

    [Fact]
    public void PopupSizing_ClampsLikeChrome()
    {
        Assert.Equal((480, 600), PopupSizing.Fit(480, 600, 1920, 1080));
        Assert.Equal((800, 600), PopupSizing.Fit(2000, 2000, 1920, 1080));
        Assert.Equal((PopupSizing.MinWidth, PopupSizing.MinHeight), PopupSizing.Fit(0, 0, 1920, 1080));
        Assert.Equal((PopupSizing.MinWidth, PopupSizing.MinHeight), PopupSizing.Fit(double.NaN, double.NaN, 1920, 1080));
        var small = PopupSizing.Fit(780, 590, 500, 400);
        Assert.True(small.w <= 484 && small.h <= 384);
    }
}

public class NativeMessagingTests
{
    const string Ext = KnownExtensions.ICloudPasswordsId;

    [Theory]
    [InlineData("com.apple.passwordmanager", true)]
    [InlineData("com.8bit.bitwarden", true)]
    [InlineData("Com.Apple", false)]
    [InlineData("a..b", false)]
    [InlineData(".a", false)]
    [InlineData("a b", false)]
    [InlineData("..\\evil", false)]
    [InlineData("", false)]
    public void HostNames(string name, bool ok) => Assert.Equal(ok, NativeMessaging.IsValidHostName(name));

    [Fact]
    public void RegistryKeys_ChromeFirst()
    {
        var keys = NativeMessaging.RegistryKeys(KnownExtensions.ICloudHost);
        Assert.Equal(@"SOFTWARE\Google\Chrome\NativeMessagingHosts\com.apple.passwordmanager", keys[0]);
        Assert.Contains(keys, k => k.Contains(@"Microsoft\Edge"));
    }

    [Fact]
    public void Manifest_ParsedAndOriginChecked()
    {
        var json = $$"""{"name":"com.apple.passwordmanager","description":"x","path":"PasswordManagerHelper.exe","type":"stdio","allowed_origins":["chrome-extension://{{Ext}}/"]}""";
        var m = NativeMessaging.ParseManifest(json, @"C:\Program Files\Common Files\Apple\Internet Services\manifest.json");
        Assert.NotNull(m);
        Assert.Equal(@"C:\Program Files\Common Files\Apple\Internet Services\PasswordManagerHelper.exe", m!.Path);
        Assert.True(NativeMessaging.Allows(m, Ext));
        Assert.False(NativeMessaging.Allows(m, KnownExtensions.BitwardenId));

        var abs = NativeMessaging.ParseManifest("""{"name":"a.b","path":"D:\\x\\h.exe","type":"stdio","allowed_origins":[]}""", @"C:\m.json");
        Assert.Equal(@"D:\x\h.exe", abs!.Path);
        Assert.False(NativeMessaging.Allows(abs, Ext));
        Assert.Null(NativeMessaging.ParseManifest("""{"name":"a.b","path":"h.exe","type":"pipe"}""", @"C:\m.json"));
        Assert.Null(NativeMessaging.ParseManifest("""{"name":"Bad Name","path":"h.exe","type":"stdio"}""", @"C:\m.json"));
        Assert.Null(NativeMessaging.ParseManifest("{", @"C:\m.json"));
    }

    [Fact]
    public void LaunchCommand_LikeChrome()
    {
        var (file, args) = NativeMessaging.LaunchCommand(@"C:\h\host.exe", Ext, 1234);
        Assert.Equal(@"C:\h\host.exe", file);
        Assert.Equal($"chrome-extension://{Ext}/ --parent-window=1234", args);
        var (bf, ba) = NativeMessaging.LaunchCommand(@"C:\h\host.bat", Ext, 0);
        Assert.Equal("cmd.exe", bf);
        Assert.Contains("\"C:\\h\\host.bat\"", ba);
    }

    [Fact]
    public void Framing_RoundTrip()
    {
        var frame = NativeMessaging.Frame("{\"cmd\":14}");
        Assert.Equal(4 + 10, frame.Length);
        Assert.Equal(10, NativeMessaging.ReadLength(frame));
        Assert.Equal("{\"cmd\":14}", Encoding.UTF8.GetString(frame, 4, frame.Length - 4));
        Assert.Null(NativeMessaging.ReadLength(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F })); // over 1 MB
        Assert.Null(NativeMessaging.ReadLength(new byte[] { 1, 2 }));
        var utf = NativeMessaging.Frame("\"é\"");
        Assert.Equal(4, NativeMessaging.ReadLength(utf)); // bytes, not chars
    }

    [Fact]
    public void BridgeCalls_Parsed()
    {
        var c = NativeMessaging.ParseBridgeCall("""{"op":"connect","port":3,"host":"com.apple.passwordmanager"}""");
        Assert.Equal(new NativeMessaging.BridgeCall("connect", 3, "com.apple.passwordmanager", null), c);
        var s = NativeMessaging.ParseBridgeCall("""{"op":"send","port":3,"msg":{"cmd":14}}""");
        Assert.Equal("""{"cmd":14}""", s!.MessageJson);
        Assert.Equal("close", NativeMessaging.ParseBridgeCall("""{"op":"close","port":3}""")!.Op);
        Assert.Null(NativeMessaging.ParseBridgeCall("""{"op":"connect","port":3,"host":"../x"}"""));
        Assert.Null(NativeMessaging.ParseBridgeCall("""{"op":"exec","port":3}"""));
        Assert.Null(NativeMessaging.ParseBridgeCall("""{"op":"send","port":0,"msg":1}"""));
        Assert.Null(NativeMessaging.ParseBridgeCall("""{"op":"send","port":2}"""));
        Assert.Null(NativeMessaging.ParseBridgeCall("[]"));
        Assert.Null(NativeMessaging.ParseBridgeCall("nope"));
    }

    [Fact]
    public void Expressions_QuoteTheMessage()
    {
        var e = NativeMessaging.DeliverExpression(2, "{\"a\":\"</script>'\\\"\"}");
        Assert.StartsWith("globalThis.__arctoliteNM && globalThis.__arctoliteNM.deliver(2, \"", e);
        Assert.DoesNotContain("</script>", e);
        Assert.Contains("closed(5, ", NativeMessaging.ClosedExpression(5, NativeMessaging.HostExited));
        Assert.Contains(NativeMessaging.BindingName, NativeMessaging.Polyfill);
    }
}

public class ExtensionPageShimTests
{
    [Fact]
    public void Shim_CarriesTargetSafely()
    {
        var js = ExtensionPageShims.PopupShim("https://example.com/login?a=1&b=</script>", false, 10, 20, 1200, 800);
        Assert.StartsWith("(() => { const T = {", js);
        Assert.DoesNotContain("</script>", js);
        Assert.Contains("\"popout\":false", js);
        Assert.Contains("\"width\":1200", js);
        Assert.EndsWith("})();", js.TrimEnd());
    }

    [Theory]
    [InlineData("chrome-extension://abcd/popup/index.html?uilocation=popout", false, "popout")]
    [InlineData("chrome-extension://abcd/popup/index.html", true, "popout")]
    [InlineData("chrome-extension://abcd/options.html", false, "tab")]
    [InlineData("https://vault.bitwarden.com/", true, "tab")]
    public void RouteWindow(string url, bool popup, string kind) => Assert.Equal(kind, ExtensionPageShims.RouteWindow(url, popup, "abcd")?.kind);

    [Theory]
    [InlineData("chrome-extension://other/popup.html")]
    [InlineData("file:///C:/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public void RouteWindow_Refuses(string url) => Assert.Null(ExtensionPageShims.RouteWindow(url, true, "abcd"));
}
