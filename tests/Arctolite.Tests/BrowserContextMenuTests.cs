using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class BrowserContextMenuTests
{
    static List<ContextCommand> Commands(List<ContextMenuEntry> m) => m.Where(e => !e.IsSeparator).Select(e => e.Command).ToList();
    static ContextMenuEntry Entry(List<ContextMenuEntry> m, ContextCommand c) => m.Single(e => e.Command == c);

    static void AssertTidy(List<ContextMenuEntry> m)
    {
        Assert.NotEmpty(m);
        Assert.False(m[0].IsSeparator);
        Assert.False(m[^1].IsSeparator);
        for (int i = 1; i < m.Count; i++) Assert.False(m[i].IsSeparator && m[i - 1].IsSeparator);
    }

    [Fact]
    public void Page_BackForwardReloadSavePrintQrTranslateSource()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { PageUri = "https://example.com/a", CanGoBack = true, Search = SearchEngine.Google });
        AssertTidy(m);
        Assert.Equal(new[]
        {
            ContextCommand.Back, ContextCommand.Forward, ContextCommand.Reload, ContextCommand.SavePageAs, ContextCommand.Print, ContextCommand.QrCode,
            ContextCommand.TranslatePage, ContextCommand.ViewSource,
        }, Commands(m));
        Assert.True(Entry(m, ContextCommand.Back).Enabled);
        Assert.False(Entry(m, ContextCommand.Forward).Enabled);
        Assert.DoesNotContain(ContextCommand.Inspect, Commands(m));
    }

    [Fact]
    public void Page_TranslatedShowsOriginal_InspectWhenTurnedOn()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { PageUri = "https://example.com/", PageTranslated = true, ShowInspect = true,
            Defaults = new[] { new DefaultMenuItem("inspectElement", "&Inspect", 77) } });
        Assert.Contains(ContextCommand.ShowOriginal, Commands(m));
        Assert.DoesNotContain(ContextCommand.TranslatePage, Commands(m));
        var inspect = m[^1];
        Assert.Equal(ContextCommand.Inspect, inspect.Command);
        Assert.Equal(77, inspect.CommandId); // the engine's Inspect element (it inspects what was clicked)
    }

    [Fact]
    public void Page_NotOnWeb_NoQrOrTranslate_SubframeOffersFrameItems()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { PageUri = "about:blank" });
        Assert.DoesNotContain(ContextCommand.QrCode, Commands(m));
        Assert.DoesNotContain(ContextCommand.ViewSource, Commands(m));
        var f = ContextMenuModel.Build(new ContextMenuInput { PageUri = "https://a.com/", FrameUri = "https://b.com/embed", IsMainFrame = false });
        Assert.Contains(ContextCommand.OpenFrameInNewTab, Commands(f));
        Assert.Contains(ContextCommand.ViewFrameSource, Commands(f));
    }

    [Fact]
    public void Link_ChromeOrder_EngineSaveLinkUsed()
    {
        var defaults = new[]
        {
            new DefaultMenuItem("openLinkInNewWindow", "Open link in new &window", 1),
            new DefaultMenuItem("saveLinkAs", "Save &link as...", 2),
            new DefaultMenuItem("copyLinkLocation", "Copy link &address", 3),
            new DefaultMenuItem("inspectElement", "Inspect", 4),
        };
        var m = ContextMenuModel.Build(new ContextMenuInput { LinkUri = "https://example.com/file.zip", LinkText = "Get it", PageUri = "https://example.com/", AIEnabled = true, Defaults = defaults });
        AssertTidy(m);
        Assert.Equal(new[]
        {
            ContextCommand.OpenLinkInNewTab, ContextCommand.OpenLinkInPrivateTab, ContextCommand.SaveLinkAs, ContextCommand.CopyLinkAddress,
            ContextCommand.CopyLinkText, ContextCommand.ShareLink, ContextCommand.AskAIAboutLink,
        }, Commands(m));
        Assert.Equal(2, Entry(m, ContextCommand.SaveLinkAs).CommandId); // goes through the engine's download path
        Assert.True(Entry(m, ContextCommand.SaveLinkAs).RunsInEngine);
        Assert.False(Entry(m, ContextCommand.CopyLinkAddress).RunsInEngine);
        Assert.DoesNotContain(m, e => e.Label.Contains("window", StringComparison.OrdinalIgnoreCase)); // one window: no "new window", no duplicate
        Assert.DoesNotContain(ContextCommand.Back, Commands(m)); // no page items over a link
    }

    [Fact]
    public void Link_InPrivateTab_NoAIAndOpensPrivate()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { LinkUri = "https://example.com/", IsPrivate = true, AIEnabled = true });
        Assert.DoesNotContain(ContextCommand.AskAIAboutLink, Commands(m));
        Assert.DoesNotContain(ContextCommand.OpenLinkInPrivateTab, Commands(m));
        Assert.Equal("Open link in new private tab", Entry(m, ContextCommand.OpenLinkInNewTab).Label);
    }

    [Fact]
    public void Link_MailtoAndJavascript()
    {
        var mail = ContextMenuModel.Build(new ContextMenuInput { LinkUri = "mailto:someone@example.com?subject=hi" });
        Assert.Contains(ContextCommand.CopyEmailAddress, Commands(mail));
        Assert.DoesNotContain(ContextCommand.OpenLinkInNewTab, Commands(mail));
        Assert.Equal("someone@example.com", ContextMenuModel.EmailOf("mailto:someone@example.com?subject=hi"));
        var js = ContextMenuModel.Build(new ContextMenuInput { LinkUri = "javascript:void(0)" });
        Assert.DoesNotContain(ContextCommand.OpenLinkInNewTab, Commands(js));
        Assert.DoesNotContain(ContextCommand.CopyLinkAddress, Commands(js));
    }

    [Fact]
    public void Image_UsesEngineCopyAndSave_AddsLensTranslateAI()
    {
        var defaults = new[]
        {
            new DefaultMenuItem("openImageInNewWindow", "Open image in new window", 10),
            new DefaultMenuItem("saveImageAs", "Save image as...", 11),
            new DefaultMenuItem("copyImage", "Copy image", 12),
            new DefaultMenuItem("copyImageLocation", "Copy image address", 13),
        };
        var m = ContextMenuModel.Build(new ContextMenuInput { Kind = ContextTargetKind.Image, SourceUri = "https://cdn.example.com/cat.jpg", AIEnabled = true, Defaults = defaults });
        AssertTidy(m);
        Assert.Equal(new[]
        {
            ContextCommand.OpenImageInNewTab, ContextCommand.SaveImageAs, ContextCommand.CopyImage, ContextCommand.CopyImageAddress,
            ContextCommand.SearchImage, ContextCommand.TranslateImage, ContextCommand.AskAIAboutImage,
        }, Commands(m));
        Assert.Equal(11, Entry(m, ContextCommand.SaveImageAs).CommandId);
        Assert.Equal(12, Entry(m, ContextCommand.CopyImage).CommandId);
        Assert.Equal("Search image with Google Lens", Entry(m, ContextCommand.SearchImage).Label);
        Assert.Equal(4, m.Count(e => !e.IsSeparator && e.Label.Contains("image", StringComparison.OrdinalIgnoreCase) && e.Command is ContextCommand.OpenImageInNewTab or ContextCommand.SaveImageAs or ContextCommand.CopyImage or ContextCommand.CopyImageAddress));
    }

    [Fact]
    public void LinkedImage_HasBothGroups_LinkFirst()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { Kind = ContextTargetKind.Image, LinkUri = "https://example.com/post", LinkText = "x", SourceUri = "data:image/png;base64,iVBORw0KGgo=" });
        var c = Commands(m);
        Assert.True(c.IndexOf(ContextCommand.OpenLinkInNewTab) < c.IndexOf(ContextCommand.SaveImageAs));
        Assert.DoesNotContain(ContextCommand.CopyLinkText, c); // Chrome doesn't offer the text of an image link
        Assert.DoesNotContain(ContextCommand.OpenImageInNewTab, c); // data: images can't be opened in a tab
        Assert.DoesNotContain(ContextCommand.CopyImageAddress, c);
        Assert.DoesNotContain(ContextCommand.SearchImage, c);
    }

    [Fact]
    public void Video_StateLabelsAndEngineLoop()
    {
        var defaults = new[]
        {
            new DefaultMenuItem("loop", "&Loop", 20, DefaultItemKind.CheckBox, Checked: true),
            new DefaultMenuItem("showAllControls", "Show &controls", 21, DefaultItemKind.CheckBox),
            new DefaultMenuItem("saveMediaAs", "Save video as...", 22),
            new DefaultMenuItem("pictureInPicture", "Picture in picture", 23),
        };
        var m = ContextMenuModel.Build(new ContextMenuInput
        {
            Kind = ContextTargetKind.Video, SourceUri = "https://v.example.com/a.mp4", Media = new MediaState(Paused: true, Muted: true, Loop: false, Controls: false, CanPictureInPicture: true), Defaults = defaults,
        });
        AssertTidy(m);
        Assert.Equal("Play", Entry(m, ContextCommand.PlayPause).Label);
        Assert.Equal("Unmute", Entry(m, ContextCommand.Mute).Label);
        var loop = Entry(m, ContextCommand.Loop);
        Assert.True(loop.Checked); // the engine's state wins
        Assert.Equal(20, loop.CommandId);
        Assert.Equal("Save video as…", Entry(m, ContextCommand.SaveMediaAs).Label);
        Assert.Equal(22, Entry(m, ContextCommand.SaveMediaAs).CommandId);
        Assert.Contains(ContextCommand.OpenInPlayer, Commands(m));
        Assert.Contains(ContextCommand.CopyMediaAddress, Commands(m));
    }

    [Fact]
    public void Audio_BlobSource_NoAddressOrPlayer()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { Kind = ContextTargetKind.Audio, SourceUri = "blob:https://x.com/123" });
        var c = Commands(m);
        Assert.Equal("Save audio as…", Entry(m, ContextCommand.SaveMediaAs).Label);
        Assert.DoesNotContain(ContextCommand.CopyMediaAddress, c);
        Assert.DoesNotContain(ContextCommand.OpenInPlayer, c);
        Assert.DoesNotContain(ContextCommand.PictureInPicture, c);
        Assert.Equal("Play / pause", Entry(m, ContextCommand.PlayPause).Label); // state unknown
    }

    [Fact]
    public void Selection_CopySearchTranslateSpeakAI()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput
        {
            Kind = ContextTargetKind.SelectedText, SelectionText = "  the quick\n brown fox jumps over the lazy dog again  ", Search = SearchEngine.DuckDuckGo, AIEnabled = true, TranslateToName = "German",
            Defaults = new[] { new DefaultMenuItem("copy", "&Copy", 5), new DefaultMenuItem("copyLinkToHighlight", "Copy link to highlight", 6) },
        });
        AssertTidy(m);
        Assert.Equal(new[]
        {
            ContextCommand.Copy, ContextCommand.SearchSelection, ContextCommand.TranslateSelection, ContextCommand.AskAIAboutSelection, ContextCommand.Speak,
            ContextCommand.Default,
        }, Commands(m));
        Assert.Equal(5, Entry(m, ContextCommand.Copy).CommandId);
        Assert.Equal("Search DuckDuckGo for “the quick brown fox jumps over…”", Entry(m, ContextCommand.SearchSelection).Label);
        Assert.Equal("Translate selection to German", Entry(m, ContextCommand.TranslateSelection).Label);
        Assert.Equal("Copy link to highlight", Entry(m, ContextCommand.Default).Label); // the engine's extra kept
        var speaking = ContextMenuModel.Build(new ContextMenuInput { SelectionText = "hi", Speaking = true });
        Assert.Contains(ContextCommand.StopSpeaking, Commands(speaking));
    }

    [Fact]
    public void Selection_ThatIsAnAddress_OffersGoTo()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { SelectionText = "example.com/docs" });
        Assert.Equal("Go to https://example.com/docs", Entry(m, ContextCommand.GoToSelection).Label);
        Assert.Equal("https://example.com/docs", ContextMenuModel.SelectionAsUrl("example.com/docs"));
        Assert.Equal("https://www.bbc.co.uk/", ContextMenuModel.SelectionAsUrl("https://www.bbc.co.uk"));
        Assert.Null(ContextMenuModel.SelectionAsUrl("hello world"));
        Assert.Null(ContextMenuModel.SelectionAsUrl("e.g."));
        Assert.Null(ContextMenuModel.SelectionAsUrl("main.js"));
        Assert.Null(ContextMenuModel.SelectionAsUrl("ftp://files.example.com"));
    }

    [Fact]
    public void Editable_SpellingFirst_EngineEditCommands_EmojiAndSubmenusKept()
    {
        var defaults = new[]
        {
            new DefaultMenuItem("spellCheck", "hello", 100),
            new DefaultMenuItem("spellCheck", "help", 101),
            new DefaultMenuItem("addToDictionary", "&Add to dictionary", 102),
            new DefaultMenuItem("other", "", -1, DefaultItemKind.Separator),
            new DefaultMenuItem("emoji", "&Emoji", 103),
            new DefaultMenuItem("undo", "&Undo", 104, Enabled: false),
            new DefaultMenuItem("redo", "&Redo", 105, Enabled: false),
            new DefaultMenuItem("cut", "Cu&t", 106),
            new DefaultMenuItem("copy", "&Copy", 107),
            new DefaultMenuItem("paste", "&Paste", 108),
            new DefaultMenuItem("pasteAndMatchStyle", "Paste as plain text", 109),
            new DefaultMenuItem("selectAll", "Select &all", 110),
            new DefaultMenuItem("spellCheck", "Spell check", 111, DefaultItemKind.Submenu, Children: new[] { new DefaultMenuItem("spellCheck", "English (United States)", 112, DefaultItemKind.CheckBox, Checked: true) }),
            new DefaultMenuItem("writingDirection", "Writing direction", 113, DefaultItemKind.Submenu, Children: new[] { new DefaultMenuItem("other", "Left to right", 114, DefaultItemKind.CheckBox) }),
        };
        var m = ContextMenuModel.Build(new ContextMenuInput { IsEditable = true, SelectionText = "helo", Defaults = defaults, AIEnabled = true });
        AssertTidy(m);
        var c = Commands(m);
        Assert.Equal(ContextCommand.Default, c[0]);
        Assert.Equal("hello", m[0].Label);
        Assert.Equal(100, m[0].CommandId);
        Assert.Equal("Add to dictionary", m[2].Label);
        Assert.False(Entry(m, ContextCommand.Undo).Enabled); // the engine knows there's nothing to undo
        Assert.Equal(106, Entry(m, ContextCommand.Cut).CommandId);
        Assert.Equal(109, Entry(m, ContextCommand.PasteAsPlainText).CommandId);
        Assert.Equal(103, Entry(m, ContextCommand.Emoji).CommandId);
        Assert.Equal(1, c.Count(x => x == ContextCommand.Copy)); // not twice for the selection
        Assert.Contains(ContextCommand.SearchSelection, c); // selected text in a box still searches
        Assert.DoesNotContain(ContextCommand.GoToSelection, c);
        var subs = m.Where(e => e.Command == ContextCommand.Submenu).ToList();
        Assert.Equal(new[] { "Spell check", "Writing direction" }, subs.Select(s => s.Label));
        var lang = ContextMenuModel.Submenu(subs[0].Children!);
        Assert.Single(lang);
        Assert.True(lang[0].Checked);
        Assert.Equal(112, lang[0].CommandId);
        Assert.DoesNotContain(ContextCommand.Back, c);
    }

    [Fact]
    public void Editable_WithoutEngineItems_StillOffersEverythingButEmoji()
    {
        var m = ContextMenuModel.Build(new ContextMenuInput { IsEditable = true });
        var c = Commands(m);
        Assert.Equal(new[] { ContextCommand.Undo, ContextCommand.Redo, ContextCommand.Cut, ContextCommand.Copy, ContextCommand.Paste, ContextCommand.PasteAsPlainText, ContextCommand.SelectAll }, c);
        Assert.False(Entry(m, ContextCommand.Cut).Enabled); // nothing selected
        Assert.True(Entry(m, ContextCommand.Paste).Enabled);
        Assert.All(m.Where(e => !e.IsSeparator), e => Assert.False(e.RunsInEngine));
    }

    [Fact]
    public void ExtensionItems_PassedThrough_DuplicatesAndKnownDropped()
    {
        var defaults = new[]
        {
            new DefaultMenuItem("back", "&Back", 1),
            new DefaultMenuItem("saveAs", "Save &as...", 2),
            new DefaultMenuItem("createQrCode", "Create QR code for this page", 3),
            new DefaultMenuItem("extension", "Bitwarden", 4, DefaultItemKind.Submenu, Children: new[] { new DefaultMenuItem("extension", "Autofill login", 5) }),
            new DefaultMenuItem("other", "Reload", 6),
            new DefaultMenuItem("extension", "Empty", 7, DefaultItemKind.Submenu, Children: Array.Empty<DefaultMenuItem>()),
        };
        var m = ContextMenuModel.Build(new ContextMenuInput { PageUri = "https://a.com/", Defaults = defaults });
        Assert.Single(m, e => e.Label == "Reload");
        Assert.Single(m, e => e.Command == ContextCommand.QrCode);
        Assert.Equal("Bitwarden", Assert.Single(m, e => e.Command == ContextCommand.Submenu).Label);
        Assert.False(Entry(m, ContextCommand.Back).RunsInEngine); // Arctolite's own back (same result, every runtime)
    }

    [Fact]
    public void Helpers()
    {
        Assert.Equal("Save & go", ContextMenuModel.CleanLabel("&Save && go"));
        Assert.Equal("https://www.bing.com/images/search?view=detailv2&iss=sbi&q=imgurl:https%3A%2F%2Fa.com%2Fb.png", ContextMenuModel.ImageSearchUrl(SearchEngine.Bing, "https://a.com/b.png"));
        Assert.StartsWith("https://lens.google.com/uploadbyurl?url=https%3A%2F%2F", ContextMenuModel.ImageSearchUrl(SearchEngine.Brave, "https://a.com/b.png"));
        Assert.Null(ContextMenuModel.ImageSearchUrl(SearchEngine.Google, "data:image/png;base64,AA=="));
        Assert.Equal("view-source:https://a.com/", ContextMenuModel.ViewSourceUrl("https://a.com/"));
        Assert.Null(ContextMenuModel.ViewSourceUrl("view-source:https://a.com/"));
        Assert.Null(ContextMenuModel.ViewSourceUrl("edge://settings"));
        Assert.Equal("https://www.google.com/search?q=a%20b%26c", ContextMenuModel.SearchUrl(SearchEngine.Google, "a b&c"));
        Assert.Equal("My page_ part 2.mhtml", ContextMenuModel.SafeFileName("My page_ part: 2", ".mhtml").Replace("  ", " "));
        Assert.Equal("Page.pdf", ContextMenuModel.SafeFileName("  ???  ", ".pdf"));
        Assert.Equal(@"C:\x\a.mhtml", ContextMenuModel.FixPageExtension(@"C:\x\a.html", singleFile: true));
        Assert.Equal(@"C:\x\a.html", ContextMenuModel.FixPageExtension(@"C:\x\a.mhtml", singleFile: false));
        Assert.Equal(@"C:\x\a.htm", ContextMenuModel.FixPageExtension(@"C:\x\a.htm", singleFile: false));
        Assert.True(ContextMenuModel.CanDownloadInPage("https://a.com/x", "https://a.com/f.zip"));
        Assert.True(ContextMenuModel.CanDownloadInPage("https://a.com/x", "blob:https://a.com/1"));
        Assert.False(ContextMenuModel.CanDownloadInPage("https://a.com/x", "https://cdn.b.com/f.zip"));
        Assert.Equal(".png", ContextMenuModel.ImageExtension(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 }));
        Assert.Equal(".jpg", ContextMenuModel.ImageExtension(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
        Assert.Null(ContextMenuModel.ImageExtension("<svg xmlns"u8));
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, ContextMenuModel.DataUriBytes("data:image/png;base64,iVBORw=="));
        Assert.Equal("<b>"u8.ToArray(), ContextMenuModel.DataUriBytes("data:text/html,%3Cb%3E"));
        Assert.Null(ContextMenuModel.DataUriBytes("https://a.com"));
    }

    [Fact]
    public void MediaScript_EncodesSourceSafely_AndStateParses()
    {
        var js = ContextMenuModel.MediaScript("loop", "https://a.com/x'); alert(1); ('.mp4");
        Assert.Contains("\"https://a.com/x\\u0027); alert(1); (\\u0027.mp4\"", js);
        Assert.EndsWith(", \"loop\")", js);
        var st = ContextMenuModel.ParseMediaState("{\"p\":false,\"mu\":true,\"l\":true,\"c\":false,\"pip\":true}");
        Assert.Equal(new MediaState(false, true, true, false, true), st);
        Assert.Null(ContextMenuModel.ParseMediaState("none"));
        Assert.Null(ContextMenuModel.ParseMediaState("{bad"));
    }
}

/// <summary>3.20 integration: where the right-click menu opens, and Inspect folded into the Developer tools switch.</summary>
public class BrowserContextMenuIntegrationTests
{
    [Fact]
    public void MenuPoint_RawPixelsAreScaledToDips()
    {
        // 150 % scaling, pointer where the click was (300,150 DIPs = 450,225 px).
        var (x, y) = ContextMenuModel.MenuPoint(450, 225, 1.5, 1.5, (300, 150), 1000, 800);
        Assert.Equal(300, x, 3);
        Assert.Equal(150, y, 3);
    }

    [Fact]
    public void MenuPoint_AlreadyDips_PointerDecides()
    {
        // A runtime that reports DIPs: the unscaled reading is the one at the pointer.
        var (x, y) = ContextMenuModel.MenuPoint(300, 150, 1.5, 1.5, (301, 149), 1000, 800);
        Assert.Equal(300, x, 3);
        Assert.Equal(150, y, 3);
    }

    [Fact]
    public void MenuPoint_KeyboardMenu_TrustsEngineAndClamps()
    {
        var (x, y) = ContextMenuModel.MenuPoint(450, 225, 1.5, 1.5, null, 1000, 800);
        Assert.Equal(300, x, 3);
        Assert.Equal(150, y, 3);
        var (cx, cy) = ContextMenuModel.MenuPoint(5000, -20, 1, 1, null, 1000, 800);
        Assert.Equal(1000, cx, 3);
        Assert.Equal(0, cy, 3);
        var (zx, _) = ContextMenuModel.MenuPoint(100, 100, 0, double.NaN, null, 1000, 800);
        Assert.Equal(100, zx, 3);
    }

    [Fact]
    public void ShowInspect_MigratesToDevTools()
    {
        var s = Arctolite.Core.Settings.SettingsSanitizer.Sanitize(new Arctolite.Core.Settings.AppSettings { Browser = new Arctolite.Core.Settings.BrowserSettings { ShowInspect = true } });
        Assert.True(s.Browser.DevTools);
        Assert.False(s.Browser.ShowInspect);
        var off = Arctolite.Core.Settings.SettingsSanitizer.Sanitize(new Arctolite.Core.Settings.AppSettings { Browser = new Arctolite.Core.Settings.BrowserSettings() });
        Assert.False(off.Browser.DevTools);
    }
}
