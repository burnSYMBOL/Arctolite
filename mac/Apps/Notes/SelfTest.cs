using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using Arctolite.UI.Apps.Notes;

namespace Arctolite;

/// <summary>Run once with the packaged program: what trimming could have broken (settings, session, syntax, vault, Word export).</summary>
static class SelfTest
{
    public static int Run(string folder)
    {
        Storage.AppsRoot = folder; int bad = 0; void Is(bool ok, string what) { if (!ok) { bad++; Console.WriteLine("  WRONG: " + what); } }
        try
        {
            var s = new NotesSettings { FontSize = 19, Preview = true, Recent = ["/a/b.txt"] }; AppHost.Save(NotesApp.Info, s); var b = AppHost.Load<NotesSettings>(NotesApp.Info); Is(b is { FontSize: 19, Preview: true, Recent: ["/a/b.txt"] }, "settings");
            var json = System.Text.Json.JsonSerializer.Serialize(new NotesSession { Windows = { new SessionWindow { Tabs = { new SessionTab { Id = "x", Caret = 7, Eol = LineEnding.CrLf } } } } }); Is(System.Text.Json.JsonSerializer.Deserialize<NotesSession>(json)?.Windows[0].Tabs[0] is { Caret: 7, Eol: LineEnding.CrLf }, "session");
            foreach (var l in NotesSyntax.Languages.Where(l => l.XshdName.Length > 0)) Is(NotesSyntax.Definition(l, EditorTheme.Dark) is not null, "syntax " + l.Name);
            Keychain.StandIn = new Dictionary<string, byte[]>(); var (v, key) = NoteVault.Create("2468pin", NotesLock.Protector, true); NotesLock.Save(v); NotesLock.Remember(key); var sealed_ = NotesLock.Seal("secret ✓"); Is(!System.Text.Encoding.UTF8.GetString(sealed_).Contains("secret"), "sealed"); Is(NotesLock.Open(System.Text.Encoding.UTF8.GetString(sealed_)) == "secret ✓", "opened"); Is(NotesLock.Vault()?.UnlockWithPin("2468pin", NotesLock.Protector) is not null && NotesLock.Vault()?.UnlockWithPin("wrong1", NotesLock.Protector) is null, "PIN");
            var blocks = NoteExport.ParseMarkdown("# Title\n\nSome **bold** text\n\n- [x] done"); using (var m = new MemoryStream()) { NoteExport.ToDocx(blocks, m, "T"); Is(m.Length > 1000, "Word"); } var f = Path.Combine(folder, "t.txt"); File.WriteAllText(f, "a\r\nb"); Is(NoteFiles.Read(f) is { Text: "a\nb", Eol: LineEnding.CrLf }, "reading"); Is(NoteFiles.Write(f, "new"u8.ToArray(), null, false, true).End == SaveEnd.Ok && File.ReadAllText(f) == "new", "writing");
            Is(MacSpelling.Available, "spelling"); Is(MacSpelling.Check("a wrongg word").Any(), "a misspelt word"); Is(Keychain.Ready, "Keychain calls"); Is(File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctoliteweb.dylib")), "web library");
        }
        catch (Exception e) { bad++; Console.WriteLine(e); }
        Console.WriteLine(bad == 0 ? "Self-test passed" : "Self-test FAILED"); return bad == 0 ? 0 : 1;
    }
}
