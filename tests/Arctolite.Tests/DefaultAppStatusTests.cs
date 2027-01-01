using Arctolite.Core.Install;

namespace Arctolite.Tests;

/// <summary>Settings › Default apps and the intro: every type each app opens, what opens it now, and the allowed "automatic".</summary>
public class DefaultAppStatusTests
{
    static IReadOnlyList<DefaultAppType> Types() => DefaultApps.Types(new[] { ".jpg", ".png", ".heic" }, new[] { ".mp4", ".mkv" }, new[] { ".mp3", ".mp4", ".flac" });
    static DefaultAppType T(string progId) => Types().First(t => t.ProgId == progId);

    [Fact]
    public void Every_app_lists_its_file_types_and_links()
    {
        var groups = DefaultAppStatus.Groups(Types());
        Assert.Equal(new[] { "browser", "reader", "photos", "player", "music", "notes", "calendar", "mail" }, groups.Select(g => g.AppKey));
        var reader = groups.Single(g => g.AppKey == "reader");
        foreach (var ext in new[] { ".pdf", ".epub", ".mobi", ".azw3", ".fb2", ".fbz", ".prc", ".cbz", ".cbr", ".cb7", ".cbt" })
            Assert.Contains(ext, reader.Keys);
        var browser = groups.Single(g => g.AppKey == "browser");
        Assert.Contains("https", browser.Keys);
        Assert.Contains(".html", browser.Keys);
        Assert.Contains("mailto", groups.Single(g => g.AppKey == "mail").Keys);
        Assert.Contains(".eml", groups.Single(g => g.AppKey == "mail").Keys);
        Assert.Contains(".ics", groups.Single(g => g.AppKey == "calendar").Keys);
        Assert.Contains(".md", groups.Single(g => g.AppKey == "notes").Keys);
        Assert.Contains(".heic", groups.Single(g => g.AppKey == "photos").Keys);
        Assert.Equal("ms-settings:defaultapps?registeredAppUser=Arctolite.Reader", reader.SettingsUri);
        Assert.Equal("ms-settings:defaultapps?registeredAppUser=Arctolite%20Browser", browser.SettingsUri);
        Assert.Equal(".epub .mobi .azw3 .azw .fb2 .fbz .prc", DefaultAppStatus.KeysLine(T("Arctolite.EPUB")));
        Assert.Equal(".ics · links: webcal:", DefaultAppStatus.KeysLine(T("Arctolite.Calendar")));
    }

    [Fact]
    public void Every_listed_type_is_registered_for_its_app_and_in_the_all_in_one_entry()
    {
        var types = Types();
        var plan = DefaultApps.Plan(@"C:\P\Arctolite.exe", @"C:\P\a.ico,0", types);
        string? V(string key, string name) => plan.LastOrDefault(w => w.Key == key && w.Name == name)?.Value;
        foreach (var g in DefaultAppStatus.Groups(types))
        {
            var cap = g.AppKey == "browser" ? DefaultApps.BrowserClientKey + @"\Capabilities" : DefaultApps.PerAppCapabilitiesKey(g.AppKey);
            Assert.Equal(cap, V(DefaultApps.RegisteredApplicationsKey, g.RegisteredName));
            foreach (var t in g.Types)
            {
                foreach (var ext in t.Extensions)
                {
                    Assert.Equal(t.ProgId, V(cap + @"\FileAssociations", ext));
                    Assert.Equal(t.ProgId, V(DefaultApps.CapabilitiesKey + @"\FileAssociations", ext));
                    Assert.Contains(plan, w => w.Key == $@"Software\Classes\{ext}\OpenWithProgids" && w.Name == t.ProgId);
                }
                foreach (var p in t.Protocols)
                {
                    Assert.Equal(t.ProgId, V(cap + @"\URLAssociations", p));
                    Assert.Equal(t.ProgId, V(DefaultApps.CapabilitiesKey + @"\URLAssociations", p));
                }
            }
        }
        Assert.Equal("Arctolite Reader", V(DefaultApps.PerAppCapabilitiesKey("reader"), "ApplicationName"));
        Assert.StartsWith(DefaultApps.AppKey + @"\", DefaultApps.PerAppCapabilitiesKey("reader")); // removed with Software\Arctolite
        foreach (var k in DefaultApps.PerAppKeys) Assert.Contains(DefaultApps.PerAppRegisteredName(k), DefaultApps.RegisteredNamesToRemove());
        Assert.Equal(DefaultApps.PerAppKeys, DefaultAppStatus.Groups(types).Where(g => g.AppKey != "browser").Select(g => g.AppKey));
    }

    [Fact]
    public void Classify_extensions()
    {
        var all = Types(); var epub = T("Arctolite.EPUB");
        DefaultHandler C(AssociationProbe p) => DefaultAppStatus.Classify(epub, ".epub", p, all);
        Assert.Equal(DefaultHandler.Arctolite, C(new("Arctolite.EPUB")));
        Assert.Equal(DefaultHandler.OtherApp, C(new("calibre.epub", OpenWith: new[] { "calibre.epub", "Arctolite.EPUB" })));
        // No choice: the class default decides; ours (set because nothing else opened it) is automatic.
        Assert.Equal(DefaultHandler.ArctoliteAutomatic, C(new(null, UserClassDefault: "Arctolite.EPUB")));
        Assert.Equal(DefaultHandler.OtherApp, C(new(null, MachineClassDefault: "Calibre.epub")));
        Assert.Equal(DefaultHandler.OtherApp, C(new(null, UserClassDefault: "Other.epub", MachineClassDefault: "Arctolite.EPUB")));
        // Nothing else registered: Windows uses Arctolite by itself.
        Assert.Equal(DefaultHandler.ArctoliteAutomatic, C(new(null, OpenWith: new[] { "Arctolite.EPUB" })));
        Assert.Equal(DefaultHandler.ArctoliteAutomatic, C(AssociationProbe.None));
        // Another app could open it and no default: Windows asks.
        Assert.Equal(DefaultHandler.WindowsAsks, C(new(null, OpenWith: new[] { "AppX123", "Arctolite.EPUB" })));
        // An earlier version's ProgID counts as Arctolite.
        Assert.Equal(DefaultHandler.Arctolite, DefaultAppStatus.Classify(T("Arctolite.Image"), ".jpg", new("ArctolitePhotos.Image"), all));
    }

    [Fact]
    public void Classify_links()
    {
        var all = Types(); var b = T("Arctolite.Browser.HTML");
        Assert.Equal(DefaultHandler.Arctolite, DefaultAppStatus.Classify(b, "https", new("Arctolite.Browser.HTML"), all));
        Assert.Equal(DefaultHandler.OtherApp, DefaultAppStatus.Classify(b, "https", new("MSEdgeHTM"), all));
        Assert.Equal(DefaultHandler.OtherApp, DefaultAppStatus.Classify(b, "http", new(null, ProtocolHandler: true), all));
        Assert.Equal(DefaultHandler.WindowsAsks, DefaultAppStatus.Classify(T("Arctolite.Mail"), "mailto", AssociationProbe.None, all));
    }

    [Fact]
    public void Claims_only_unhandled_extensions_and_gives_them_back()
    {
        var all = Types();
        Assert.True(DefaultAppStatus.ShouldClaim(".cbr", new(null, OpenWith: new[] { "Arctolite.CBZ" }), all));
        Assert.False(DefaultAppStatus.ShouldClaim(".cbr", new("Something"), all)); // you chose: never touched
        Assert.False(DefaultAppStatus.ShouldClaim(".cbr", new(null, MachineClassDefault: "WinRAR"), all));
        Assert.False(DefaultAppStatus.ShouldClaim(".cbr", new(null, OpenWith: new[] { "WinRAR" }), all));
        Assert.False(DefaultAppStatus.ShouldClaim(".cbr", new(null, UserClassDefault: "Arctolite.CBZ"), all)); // already
        Assert.False(DefaultAppStatus.ShouldClaim("mailto", AssociationProbe.None, all)); // links: never
        Assert.True(DefaultAppStatus.ShouldRelease(".cbr", new(null, UserClassDefault: "Arctolite.CBZ", OpenWith: new[] { "WinRAR" }), all));
        Assert.True(DefaultAppStatus.ShouldRelease(".cbr", new(null, UserClassDefault: "Arctolite.CBZ", MachineClassDefault: "WinRAR"), all));
        Assert.False(DefaultAppStatus.ShouldRelease(".cbr", new(null, UserClassDefault: "Arctolite.CBZ"), all));
        Assert.False(DefaultAppStatus.ShouldRelease(".cbr", new(null, UserClassDefault: "WinRAR", OpenWith: new[] { "X" }), all)); // not ours

        var probes = new Dictionary<string, AssociationProbe> { [".pdf"] = new("AcroExch.Document"), [".cbz"] = new(null, UserClassDefault: "Arctolite.CBZ", OpenWith: new[] { "7-Zip.cbz" }) };
        var (claim, release) = DefaultAppStatus.ClassDefaults(all, k => probes.TryGetValue(k, out var p) ? p : AssociationProbe.None);
        Assert.Contains(claim, w => w.Key == @"Software\Classes\.cbr" && w.Name == "" && w.Value == "Arctolite.CBZ");
        Assert.Contains(claim, w => w.Key == @"Software\Classes\.epub" && w.Value == "Arctolite.EPUB");
        Assert.DoesNotContain(claim, w => w.Key.EndsWith(".pdf"));
        Assert.Equal(new[] { ".cbz" }, release);
        // ".mp4" is both a video and a music type: one write, not two fighting over the same key.
        Assert.Equal(claim.Count, claim.Select(w => w.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Single(claim, w => w.Key == @"Software\Classes\.mp4");
    }

    [Fact]
    public void Status_lines_and_what_is_left()
    {
        var all = Types();
        var probes = new Dictionary<string, AssociationProbe>
        {
            [".mp4"] = new("Arctolite.Video"),
            [".mkv"] = new("VLC.mkv"),
            [".cbz"] = new(null, UserClassDefault: "Arctolite.CBZ"),
            [".cbr"] = new(null, UserClassDefault: "Arctolite.CBZ"),
            [".cb7"] = new(null, UserClassDefault: "Arctolite.CBZ"),
            [".cbt"] = new(null, UserClassDefault: "Arctolite.CBZ"),
            [".pdf"] = new("MSEdgePDF"),
            [".eml"] = new(null, OpenWith: new[] { "Outlook.File.eml" }),
            ["mailto"] = new(null, ProtocolHandler: true),
        };
        AssociationProbe P(string k) => probes.TryGetValue(k, out var p) ? p : new(null, MachineClassDefault: "Other");
        var video = DefaultAppStatus.Of(T("Arctolite.Video"), P, all);
        Assert.Equal((1, 2), (video.Ours, video.Total));
        Assert.Equal(".mkv", Assert.Single(video.Remaining).Display);
        Assert.Equal("1 of 2 — still to set: .mkv", DefaultAppStatus.Describe(video));
        var comics = DefaultAppStatus.Of(T("Arctolite.CBZ"), P, all);
        Assert.True(comics.AllOurs);
        Assert.Equal("✓ Arctolite (automatic)", DefaultAppStatus.Describe(comics));
        Assert.Equal("Another app", DefaultAppStatus.Describe(DefaultAppStatus.Of(T("Arctolite.PDF"), P, all)));
        var mail = DefaultAppStatus.Of(T("Arctolite.Mail"), P, all);
        Assert.Equal(new[] { DefaultHandler.WindowsAsks, DefaultHandler.OtherApp }, mail.Keys.Select(k => k.Handler));
        Assert.Equal("mailto:", mail.Keys[1].Display);
        Assert.Equal("Another app or Windows asks", DefaultAppStatus.Describe(mail));
        Assert.Equal("✓ Arctolite", DefaultAppStatus.Describe(new TypeStatus(T("Arctolite.PDF"), new[] { new KeyStatus(".pdf", DefaultHandler.Arctolite) })));

        var statuses = all.Select(t => DefaultAppStatus.Of(t, P, all)).ToList();
        var groups = DefaultAppStatus.Groups(all);
        var left = DefaultAppStatus.Remaining(groups, statuses).Select(g => g.AppKey).ToList();
        Assert.Contains("player", left);
        Assert.Contains("reader", left); // PDFs and e-books still to set, though comics are done
        Assert.Equal("✓ Opens all of these", DefaultAppStatus.DescribeApp(new[] { comics }));
        Assert.Equal("1 type left to set", DefaultAppStatus.DescribeApp(new[] { video }));
        Assert.Contains("open in Arctolite", DefaultAppStatus.Overall(statuses));
        Assert.Equal("✓ Everything below opens in Arctolite.", DefaultAppStatus.Overall(new[] { comics }));
    }
}
