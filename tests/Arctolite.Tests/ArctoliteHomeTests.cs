using Arctolite.Core.Layout;
using Arctolite.Core.Models;

namespace Arctolite.Tests;

public class ArctoliteHomeTests
{
    /// <summary>Keys and their tile names, as the launcher passes them (ShortLabel / extra labels).</summary>
    static readonly (string Key, string Label)[] All =
    {
        ("files", "Files"), ("player", "Player"), ("photos", "Photos"), ("browser", "Browser"), ("music", "Music"), ("notes", "Notes"),
        ("reader", "Reader"), ("calendar", "Calendar"), ("calculator", "Calculator"), ("weather", "Weather"), ("camera", "Camera"),
        ("clock", "Clock"), ("mail", "Mail"), ("news", "News"), ("reminders", "Reminders"), ("whiteboard", "Whiteboard"), ("ai", "AI"),
        ("maps", "Maps"), ("messages", "Messages"), ("podcasts", "Podcasts"), ("translate", "Translate"), ("memos", "Voice Memos"),
        ("bible", "Bible"), ("almanac", "Almanac"), ("edges", "Edges"), ("center", "Center"), ("assist", "Assist"),
    };

    static string Id(string key) => "custom:arctolite" + key;
    static List<ArctoliteHomeApp> Apps(IEnumerable<string>? keys = null)
    {
        var set = keys?.ToHashSet();
        return All.Where(a => set is null || set.Contains(a.Key)).Select(a => new ArctoliteHomeApp(Id(a.Key), a.Key, a.Label)).ToList();
    }
    static List<string> Alphabetical(IEnumerable<string>? keys = null) =>
        Apps(keys).OrderBy(a => a.Label, StringComparer.InvariantCultureIgnoreCase).Select(a => a.Id).ToList();

    static LayoutEngine Engine(IEnumerable<string> ids, int capacity = 24, bool autoAlign = true)
    {
        var e = new LayoutEngine(new LayoutDoc(), capacity, autoAlign);
        foreach (var id in ids) e.Append(TileModel.ForApp(id));
        e.Normalize();
        return e;
    }

    static TileModel Legacy(string name, string group, params string[] ids) =>
        new() { Folder = new FolderModel { Name = name, Group = group, AppIds = ids.ToList() } };

    static List<string?> Order(LayoutEngine e) => e.AllTilesInOrder().Select(t => t.AppId ?? "folder:" + t.Folder!.Name).ToList();

    [Fact]
    public void FreshLayout_PutsArctoliteAppsFirstOnPageOne_Alphabetically_NoFolders()
    {
        var user = Enumerable.Range(0, 30).Select(i => "app" + i).ToList();
        var e = Engine(user.Concat(All.Select(a => Id(a.Key))), capacity: 30);
        Assert.True(ArctoliteHome.Apply(e, Apps()));

        var page1 = e.Page(0).Tiles.OrderBy(t => t.Slot).ToList();
        Assert.DoesNotContain(e.AllTilesInOrder(), t => t.IsFolder);
        Assert.Equal(Alphabetical(), page1.Take(All.Length).Select(t => t.AppId));
        Assert.Equal("custom:arctoliteai", page1[0].AppId); // "AI" < "Almanac" < "Assist"…
        // The user's tiles keep their order after them, spilling onto page 2.
        Assert.Equal(user, e.AllTilesInOrder().Where(t => t.AppId!.StartsWith("app")).Select(t => t.AppId));
        Assert.Equal(1, e.FindApp("app10")!.Value.Page);
        Assert.Equal(ArctoliteHome.Version, e.Doc.HomeFolders);
        Assert.False(ArctoliteHome.Apply(e, Apps())); // once
    }

    [Fact]
    public void WaitsUntilAnArctoliteAppIsOnHome()
    {
        var e = Engine(new[] { "a", "b" });
        Assert.False(ArctoliteHome.Apply(e, Apps()));
        Assert.Equal(0, e.Doc.HomeFolders);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Migration_DissolvesArctoliteFolders_KeepsUserFoldersAndTheirApps(int fromVersion)
    {
        var e = new LayoutEngine(new LayoutDoc(), 24, true);
        e.Append(Legacy("Media", "media", Id("player"), Id("photos"), "user:vlc")); // the user put VLC in our folder
        e.Append(Legacy("Productivity", "productivity", Id("notes"), Id("calendar")));
        e.Append(Legacy("Utilities", "utilities", Id("calculator"), Id("clock"), Id("browser"), Id("center")));
        e.Append(TileModel.ForApp(Id("files")));
        e.Append(TileModel.ForApp(Id("ai")));
        e.Append(TileModel.ForApp("mine1"));
        e.Append(new TileModel { Folder = new FolderModel { Name = "Work", AppIds = { "user:excel", Id("mail") } } }); // the user's own
        e.Append(TileModel.ForApp("mine2"));
        e.Normalize();
        e.Doc.HomeFolders = fromVersion;
        e.Doc.FolderedApps = All.Select(a => Id(a.Key)).ToList();
        var keys = new[] { "player", "photos", "notes", "calendar", "calculator", "clock", "browser", "center", "files", "ai", "mail" };

        Assert.True(ArctoliteHome.Apply(e, Apps(keys)));

        var loose = keys.Where(k => k != "mail").ToList();
        Assert.Equal(Alphabetical(loose).Concat(new[] { "user:vlc", "mine1", "folder:Work", "mine2" }), Order(e));
        var work = e.AllTilesInOrder().Single(t => t.IsFolder);
        Assert.Equal(new[] { "user:excel", Id("mail") }, work.Folder!.AppIds); // never dissolved, Mail stays in it
        Assert.Null(work.Folder.Group);
        Assert.Equal(ArctoliteHome.Version, e.Doc.HomeFolders);
    }

    [Fact]
    public void Migration_RunsEvenWithNoArctoliteAppLeft_ToDissolveOldFolders()
    {
        var e = new LayoutEngine(new LayoutDoc(), 24, true);
        e.Append(Legacy("Media", "media", "user:a", "user:b"));
        e.Append(TileModel.ForApp("x"));
        e.Normalize();
        e.Doc.HomeFolders = 2;
        Assert.True(ArctoliteHome.Apply(e, Apps()));
        Assert.Equal(new[] { "user:a", "user:b", "x" }, Order(e));
    }

    [Fact]
    public void Migration_FreePlacement_KeepsOtherTilesAndSpills()
    {
        var e = new LayoutEngine(new LayoutDoc(), 6, autoAlign: false);
        var media = Legacy("Media", "media", Id("player"), Id("music"), "user:vlc");
        media.Slot = 2;
        e.Doc.Pages.Clear();
        e.Doc.Pages.Add(new PageModel { Tiles = { TileModel.ForApp("u1", 0), media, TileModel.ForApp("u2", 5) } });
        e.Normalize();
        e.Doc.HomeFolders = 2;
        Assert.True(ArctoliteHome.Apply(e, Apps(new[] { "player", "music" })));
        var ids = e.AllTilesInOrder().Select(t => t.AppId).ToList();
        Assert.Equal(new[] { Id("music"), Id("player") }, e.Page(0).Tiles.OrderBy(t => t.Slot).Take(2).Select(t => t.AppId));
        foreach (var u in new[] { "u1", "u2", "user:vlc" }) Assert.Contains(u, ids);
        Assert.Equal(5, ids.Count);
    }

    [Fact]
    public void ArctoliteAppMovedElsewhereByHand_IsBroughtBackOnce_ThenSticks()
    {
        var e = Engine(new[] { "u1", "u2" }.Concat(new[] { "files", "notes" }.Select(Id)));
        ArctoliteHome.Apply(e, Apps(new[] { "files", "notes" }));
        Assert.Equal(new[] { Id("files"), Id("notes"), "u1", "u2" }, Order(e));
        e.MoveTile(e.FindApp(Id("notes"))!.Value.Tile.Id, 0, 3);
        Assert.False(ArctoliteHome.Apply(e, Apps(new[] { "files", "notes" })));
        Assert.Equal(new[] { Id("files"), "u1", "u2", Id("notes") }, Order(e));
    }

    [Fact]
    public void NewArctoliteApp_TakesItsAlphabeticalPlace()
    {
        var keys = new[] { "ai", "files", "notes" };
        var e = Engine(new[] { "u1" }.Concat(keys.Select(Id)));
        ArctoliteHome.Apply(e, Apps(keys));
        Assert.Equal(new[] { Id("ai"), Id("files"), Id("notes"), "u1" }, Order(e));

        e.PlaceApp(Id("clock")); // appended at the end, as Sync does
        e.PlaceApp(Id("weather"));
        Assert.True(ArctoliteHome.Apply(e, Apps(keys.Append("clock").Append("weather"))));
        Assert.Equal(new[] { Id("ai"), Id("clock"), Id("files"), Id("notes"), Id("weather"), "u1" }, Order(e));
    }

    [Fact]
    public void NewArctoliteApp_InAUserFolder_StaysThere()
    {
        var e = Engine(new[] { Id("files"), "u1", "u2" });
        ArctoliteHome.Apply(e, Apps(new[] { "files" }));
        var u1 = e.FindApp("u1")!.Value.Tile;
        e.CreateFolder(u1.Id, Id("music"), "Mine");
        Assert.True(ArctoliteHome.Apply(e, Apps(new[] { "files", "music" })));
        Assert.Equal(new[] { "u1", Id("music") }, e.FindApp(Id("music"))!.Value.Tile.Folder!.AppIds);
    }

    [Fact]
    public void ForgottenApp_IsPlacedAgainWhenItComesBack()
    {
        var e = Engine(new[] { Id("files"), Id("maps"), "u1" });
        ArctoliteHome.Apply(e, Apps(new[] { "files", "maps" }));
        e.RemoveAppEverywhere(Id("maps"));
        ArctoliteHome.Forget(e.Doc, Id("maps"));
        e.PlaceApp(Id("maps"));
        Assert.True(ArctoliteHome.Apply(e, Apps(new[] { "files", "maps" })));
        Assert.Equal(new[] { Id("files"), Id("maps"), "u1" }, Order(e));
    }

    [Fact]
    public void LayoutDocClone_KeepsVersionAndPlacedApps()
    {
        var e = Engine(new[] { Id("files") });
        ArctoliteHome.Apply(e, Apps(new[] { "files" }));
        var c = e.Doc.DeepClone();
        Assert.Equal(ArctoliteHome.Version, c.HomeFolders);
        Assert.Equal(e.Doc.FolderedApps, c.FolderedApps);
    }
}

public class HomeDropTests
{
    static readonly DropGrid G = new(OriginX: 0, OriginY: 0, PitchX: 100, PitchY: 120, TileW: 90, TileH: 110, Icon: 60, Cols: 4, Rows: 3);

    static LayoutEngine Engine(params TileModel[] tiles)
    {
        var e = new LayoutEngine(new LayoutDoc(), 12, true);
        foreach (var t in tiles) e.Append(t);
        e.Normalize();
        return e;
    }

    [Fact]
    public void Grid_SlotAndIconCentre()
    {
        Assert.Equal(0, G.SlotAt(10, 10));
        Assert.Equal(5, G.SlotAt(145, 150));
        Assert.Equal(11, G.SlotAt(9999, 9999)); // clamped
        Assert.Equal((145.0, 154.0), G.IconCenter(5));
        Assert.True(G.OverIcon(5, 150, 160));
        Assert.False(G.OverIcon(5, 145 + 28, 154)); // 28 > 0.36 * 60
        Assert.True(G.OverIcon(5, 145 + 28, 154, sticky: true)); // but it may wander once forming
    }

    [Fact]
    public void ActionFor_AppOnApp_AppOnFolder_AndNot()
    {
        var app = TileModel.ForApp("b");
        var folder = new TileModel { Folder = new FolderModel { Name = "F", AppIds = { "c", "d" } } };
        var smart = TileModel.ForSmartFolder("recent", "Recent");
        Assert.Equal(DropAction.CreateFolder, HomeDrop.ActionFor("t", "a", app));
        Assert.Equal(DropAction.AddToFolder, HomeDrop.ActionFor("t", "a", folder));
        Assert.Equal(DropAction.Reorder, HomeDrop.ActionFor("t", "c", folder)); // already in it
        Assert.Equal(DropAction.Reorder, HomeDrop.ActionFor("t", "a", smart));
        Assert.Equal(DropAction.Reorder, HomeDrop.ActionFor("t", null, app)); // a dragged folder doesn't merge
        Assert.Equal(DropAction.Reorder, HomeDrop.ActionFor(app.Id, "b", app)); // itself
        Assert.Equal(DropAction.Reorder, HomeDrop.ActionFor("t", "a", null));
    }

    [Fact]
    public void MergeTarget_OnlyOverTheIcon()
    {
        var a = TileModel.ForApp("a"); var b = TileModel.ForApp("b");
        var e = Engine(a, b);
        var (cx, cy) = G.IconCenter(1);
        Assert.Same(b, HomeDrop.MergeTarget(e, G, 0, cx + 5, cy - 5, a.Id, "a"));
        Assert.Null(HomeDrop.MergeTarget(e, G, 0, cx + 40, cy, a.Id, "a")); // the gap between icons: reorder
        Assert.Null(HomeDrop.MergeTarget(e, G, 0, cx, cy, b.Id, "b")); // over itself
        Assert.Null(HomeDrop.MergeTarget(e, G, 0, G.IconCenter(5).X, G.IconCenter(5).Y, a.Id, "a")); // empty slot
        Assert.Same(b, HomeDrop.MergeTarget(e, G, 0, cx + 30, cy, a.Id, "a", current: b.Id)); // sticky
    }

    [Fact]
    public void Hover_FormsAtOnce_ArmsAfterTheDwell_ResetsOnANewTarget()
    {
        var h = new FolderHover();
        Assert.Equal(FolderHoverState.None, h.Update(null, 0));
        Assert.Equal(FolderHoverState.Forming, h.Update("x", 1000));
        Assert.Equal(FolderHoverState.Forming, h.Update("x", 1000 + HomeDrop.FolderDwellMs - 1));
        Assert.Equal(FolderHoverState.Armed, h.Update("x", 1000 + HomeDrop.FolderDwellMs));
        Assert.Equal(FolderHoverState.Forming, h.Update("y", 1500));
        Assert.Equal("y", h.Target);
        Assert.Equal(FolderHoverState.None, h.Update(null, 1600));
        Assert.Null(h.Target);
    }

    [Theory]
    [InlineData("Productivity", "Productivity", "Productivity")]
    [InlineData("Productivity", "productivity", "Productivity")]
    [InlineData("Games", "Productivity", "Folder")]
    [InlineData("Other", "Other", "Folder")]
    [InlineData(null, "Games", "Folder")]
    public void FolderName_CommonCategoryElseFolder(string? a, string? b, string expected) =>
        Assert.Equal(expected, HomeDrop.FolderName(a, b));

    [Fact]
    public void Merge_AppOnApp_MakesANamedFolder_AppOnFolder_AddsIt()
    {
        var a = TileModel.ForApp("a"); var b = TileModel.ForApp("b"); var c = TileModel.ForApp("c");
        var e = Engine(a, b, c);
        var cats = new Dictionary<string, string> { ["a"] = "Games", ["b"] = "Games", ["c"] = "Music" };
        var f = HomeDrop.Merge(e, a.Id, "a", b.Id, id => cats.GetValueOrDefault(id));
        Assert.NotNull(f);
        Assert.Equal("Games", f!.Folder!.Name);
        Assert.Equal(new[] { "b", "a" }, f.Folder.AppIds);
        Assert.Null(e.FindTile(a.Id));
        Assert.Equal(2, e.Page(0).Tiles.Count);

        var g = HomeDrop.Merge(e, c.Id, "c", f.Id, id => cats.GetValueOrDefault(id));
        Assert.Same(f, g);
        Assert.Equal(new[] { "b", "a", "c" }, f.Folder.AppIds);
        Assert.Single(e.Page(0).Tiles);
        Assert.Null(f.Folder.Group); // folders you make are never dissolved by the Arctolite migration
    }
}
