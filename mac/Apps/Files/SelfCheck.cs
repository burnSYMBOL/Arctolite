using Arctolite.Files;
using Arctolite.Services;

namespace Arctolite;

/// <summary>The packaged app tries everything that is macOS' own once, without a window, on files it makes in a temporary folder.</summary>
static class SelfCheck
{
    public static int Run()
    {
        Avalonia.Skia.SkiaPlatform.Initialize(); int bad = 0; void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); } var dir = Directory.CreateTempSubdirectory("arctolite-files-").FullName; dir = Disk.Real(dir)!;
        try
        {
            var f = Path.Combine(dir, "ü test.txt"); File.WriteAllText(f, "hello"); Directory.CreateDirectory(dir + "/to"); Is(Transfer.Run([f], dir + "/to", false).Good && File.ReadAllText(dir + "/to/ü test.txt") == "hello", "copy"); Is(Transfer.Run([f], dir + "/to", true, _ => (Answer.KeepBoth, false)).Good && File.Exists(dir + "/to/ü test 2.txt"), "move"); f = dir + "/to/ü test.txt"; Tags.Set(f, 0, true); Is(Tags.Of(f) == 1, "tags"); Is(Native.IconFor(".pdf", 64) is null ? false : true, "icons by kind"); Is(Native.IconOf("/System/Applications/Calculator.app", 64) is not null, "an app's icon"); Is(Kinds.Describe(".pdf").Length > 0, "kinds: " + Kinds.Describe(".pdf")); Is(Native.Look(f, 256) is not null, "Quick Look pictures"); Is(Native.AppsFor(f).Count > 0, "Open With"); Is(Packages.Is("X.app") && !Packages.Is("X.txt"), "packages"); Is(Drives.All().Count > 0, "drives"); Is(Disk.Room(dir) > 0, "free space");
            var z = Archives.Zip([dir + "/to"], dir).GetAwaiter().GetResult(); Is(Archives.Unpack(z.To, dir).GetAwaiter().GetResult().Steps.Count == 1, "zip and unpack"); Is(ArchivesList(z.To) > 0, "archives are listed"); using (var got = new ManualResetEventSlim()) using (var w = new Watcher(_ => got.Set())) { w.Set([dir]); File.WriteAllText(dir + "/new.txt", ""); Is(got.Wait(3000), "watching folders"); } Trash(dir, Is); Quick(dir, Is); FilesApp.Settings.Servers.Add(new() { Url = "smb://x", Name = "x" }); FilesApp.Settings.Pinned.Add("x"); var json = System.Text.Json.JsonSerializer.Serialize(FilesApp.Settings); Is(json.Contains("SmartFolders") && System.Text.Json.JsonSerializer.Deserialize<MacFilesSettings>(json)!.Files.SmartFolders!.Count > 0, "settings");
        }
        catch (Exception e) { bad++; Console.WriteLine("FAIL " + e); } finally { try { Directory.Delete(dir, true); } catch (IOException) { } } Console.WriteLine(bad == 0 ? "PASSED" : "FAILED"); return bad == 0 ? 0 : 1;
    }
    static void Trash(string dir, Action<bool, string> Is)
    {
        var bin = dir + "/bin"; Directory.CreateDirectory(bin); TrashCan.StandIn = () => [bin]; File.WriteAllText(bin + "/a.txt", "a"); var s = Disk.Look(bin + "/a.txt"); TrashCan.Note([new(dir + "/was.txt", bin + "/a.txt", s.Ino)]); var all = TrashCan.All(); Is(all is [{ From: var from }] && from == dir + "/was.txt" && all[0].When > DateTime.Now.AddMinutes(-5), "the Trash's notes"); Is(TrashCan.Back(all).Good && File.Exists(dir + "/was.txt"), "put back"); File.WriteAllText(bin + "/b.txt", "b"); Is(TrashCan.Delete([bin + "/b.txt"]).Good && !File.Exists(bin + "/b.txt"), "delete for good"); TrashCan.StandIn = null;
    }
    static void Quick(string dir, Action<bool, string> Is)
    {
        var t = dir + "/note.txt"; File.WriteAllText(t, "hello"); var pdf = QuickActions.Pdf([t, t], dir, "both"); Is(Native.PdfPages(pdf.To) == 2, "makes PDFs"); Native.IconFor(".txt", 128)!.Save(dir + "/pic.png"); var j = QuickActions.Convert(dir + "/pic.png", QuickActions.Formats[0], 0, false); Is(new FileInfo(j.To).Length > 100, "converts pictures"); Is(QuickActions.Convert(dir + "/pic.png", QuickActions.Formats[1], 0, true).To.EndsWith(".heic"), "writes HEIC");
        var z = QuickActions.LockedZip_([t], dir, "geheim", null, default); bool asks = false; try { Archives.Unpack(z.To, dir + "/to").GetAwaiter().GetResult(); } catch (LockedArchive) { asks = true; } Is(asks && Archives.Unpack(z.To, dir + "/to", null, "", null, default, "geheim").GetAwaiter().GetResult().Steps is [var s] && File.ReadAllText(s.To) == "hello", "locks and unlocks a zip"); Tags.SetNamed(t, "Mine", true); Is(Tags.All(t).Others is ["Mine"], "tags of any name");
        var v = LiveLook.Make(pdf.To); Is(LiveLook.Has(v), "macOS' Quick Look view"); LiveLook.Drop(v); Is(Servers.Works, "macOS' way to connect to servers"); Is(Nearby.Works, "macOS' way to find them nearby"); var no = Cloud.Free(t); var no2 = Cloud.Fetch(t); Console.WriteLine("     " + no + " / " + no2); Is(no is not null && no2 is not null && File.Exists(t), "macOS' iCloud calls, refused for a file that isn't there");
    }
    static int ArchivesList(string p) => Archives.List(p).GetAwaiter().GetResult().Files;
}
