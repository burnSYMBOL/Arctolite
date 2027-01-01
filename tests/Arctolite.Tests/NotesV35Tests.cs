using System.Globalization;
using System.IO.Compression;
using System.Text;
using Arctolite.Core.Apps.Notes;

namespace Arctolite.Tests;

public class NotesV35Tests
{
    sealed class FakeDpapi : IKeyProtector
    {
        // Stands in for DPAPI: reversible, but not the identity (so a missing unwrap shows up).
        public byte[] Protect(byte[] d) => d.Select(b => (byte)(b ^ 0x5A)).Reverse().ToArray();
        public byte[] Unprotect(byte[] d) => d.Reverse().Select(b => (byte)(b ^ 0x5A)).ToArray();
    }

    static string TempDir() => Directory.CreateTempSubdirectory("arctolite-notes-").FullName;

    // ───────── history ─────────

    [Fact]
    public void History_ThrottlesSaves()
    {
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0);
        Assert.True(NoteHistory.ShouldRecord(null, null, "a", manual: false, t0));
        Assert.False(NoteHistory.ShouldRecord(t0, "a", "a", manual: true, t0.AddHours(1)));
        Assert.False(NoteHistory.ShouldRecord(t0, "a", "ab", manual: false, t0.AddMinutes(2)));
        Assert.True(NoteHistory.ShouldRecord(t0, "a", "ab", manual: false, t0.AddMinutes(6)));
        Assert.True(NoteHistory.ShouldRecord(t0, "a", "ab", manual: true, t0.AddSeconds(40)));
    }

    [Fact]
    public void History_RecordsListsReadsSeedsAndMoves()
    {
        var dir = TempDir();
        try
        {
            var h = new NoteHistory(Path.Combine(dir, "History"));
            var note = Path.Combine(dir, "a.md");
            File.WriteAllText(note, "first");
            h.Seed(note);
            var t = DateTime.Now;
            Assert.False(h.Record(note, "first", manual: true, t)); // same as the seeded version
            Assert.True(h.Record(note, "second", manual: true, t.AddMinutes(1)));
            Assert.False(h.Record(note, "third", manual: false, t.AddMinutes(2))); // too soon for an autosave
            Assert.True(h.Record(note, "third", manual: false, t.AddMinutes(7)));
            var list = h.List(note);
            Assert.Equal(3, list.Count);
            Assert.Equal("third", NoteHistory.Read(list[0]));
            Assert.Equal("first", NoteHistory.Read(list[^1]));

            var moved = Path.Combine(dir, "b.md");
            h.Move(note, moved);
            Assert.Empty(h.List(note));
            Assert.Equal(3, h.List(moved).Count);
            h.Delete(moved);
            Assert.Empty(h.List(moved));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Diff_FindsAddedAndRemovedLines()
    {
        var d = LineDiff.Compute("a\nb\nc\nd", "a\nc\nd\ne");
        Assert.Equal(new[] { "a", "b", "c", "d", "e" }, d.Select(l => l.Text));
        Assert.Equal(LineDiff.Kind.Removed, d[1].Kind);
        Assert.Equal(LineDiff.Kind.Added, d[4].Kind);
        Assert.Equal((1, 1), LineDiff.Count(d));
        Assert.All(LineDiff.Compute("x\ny", "x\ny"), l => Assert.Equal(LineDiff.Kind.Same, l.Kind));
        Assert.Equal((2, 0), LineDiff.Count(LineDiff.Compute("", "p\nq")));
    }

    // ───────── templates ─────────

    [Fact]
    public void Templates_ExpandDatesAndPlaceTheCaret()
    {
        var now = new DateTime(2026, 12, 6, 9, 30, 0);
        var (text, caret) = NoteTemplates.Expand("# {weekday} {date}\n{cursor}rest {cursor}", now, CultureInfo.GetCultureInfo("en-GB"));
        Assert.StartsWith("# Sunday 6 December 2026\n", text);
        Assert.DoesNotContain("{cursor}", text);
        Assert.Equal(text.IndexOf("rest", StringComparison.Ordinal), caret);
        Assert.Equal(3, NoteTemplates.BuiltIns.Count);
        Assert.All(NoteTemplates.BuiltIns, t => Assert.Contains(NoteTemplates.Cursor, t.Text));
    }

    [Fact]
    public void Templates_UserOnesSaveLoadAndDelete()
    {
        var dir = TempDir();
        try
        {
            var path = NoteTemplates.SaveUser(dir, "Weekly: review?", "# Review {date}\n");
            Assert.Equal("Weekly  review.md", Path.GetFileName(path));
            var list = NoteTemplates.LoadUser(dir);
            Assert.Single(list);
            Assert.False(list[0].BuiltIn);
            Assert.True(NoteTemplates.DeleteUser(list[0]));
            Assert.Empty(NoteTemplates.LoadUser(dir));
            Assert.False(NoteTemplates.DeleteUser(NoteTemplates.BuiltIns[0]));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ───────── locked notes ─────────

    [Fact]
    public void Vault_PinUnlocks_WrongPinDoesnt_AndNotesStayUnreadable()
    {
        var p = new FakeDpapi();
        var (vault, key) = NoteVault.Create("2468", p, withHello: false, rounds: 1000);
        var json = vault.ToJson();
        Assert.DoesNotContain(Convert.ToBase64String(key), json);
        var again = NoteVault.FromJson(json)!;
        Assert.Equal(key, again.UnlockWithPin("2468", p));
        Assert.Null(again.UnlockWithPin("1357", p));
        Assert.Null(again.UnlockWithHello(p));

        var locked = NoteVault.Encrypt(key, "Secret plans: the surprise party");
        Assert.DoesNotContain("Secret", locked);
        Assert.DoesNotContain("party", locked);
        Assert.Equal("Secret plans: the surprise party", NoteVault.Decrypt(key, locked));
        Assert.Null(NoteVault.Decrypt(new byte[32], locked));
        Assert.Null(NoteVault.Decrypt(key, "{\"V\":1,\"Data\":\"AAAA\"}"));
    }

    [Fact]
    public void Vault_HelloAndChangedPin()
    {
        var p = new FakeDpapi();
        var (vault, key) = NoteVault.Create("1111", p, withHello: true, rounds: 1000);
        Assert.True(vault.UsesHello);
        Assert.Equal(key, vault.UnlockWithHello(p));
        vault.ChangePin("98765", key, p);
        Assert.Null(vault.UnlockWithPin("1111", p));
        Assert.Equal(key, vault.UnlockWithPin("98765", p));
        Assert.False(NoteVault.IsAcceptablePin("12"));
        Assert.False(NoteVault.IsAcceptablePin(" 1234"));
        Assert.Throws<ArgumentException>(() => NoteVault.Create("1", p, false, 1000));
    }

    [Fact]
    public void PinThrottle_SlowsDownAfterFiveMisses()
    {
        var t = new PinThrottle();
        var now = DateTime.UtcNow;
        for (int i = 0; i < 4; i++) t.Miss(now);
        Assert.Equal(TimeSpan.Zero, t.Wait(now));
        t.Miss(now);
        Assert.True(t.Wait(now) > TimeSpan.FromSeconds(10));
        t.Hit();
        Assert.Equal(TimeSpan.Zero, t.Wait(now));
    }

    // ───────── export ─────────

    [Fact]
    public void Markdown_ParsesBlocksAndInlines()
    {
        var md = "# Title\n\nSome **bold** and *it* and `code` and [a link](https://example.com).\n\n- one\n  - two\n- [x] done\n- [ ] todo\n3. three\n> quoted\n\n```\nx = 1\n```\n---\n";
        var b = NoteExport.ParseMarkdown(md);
        Assert.Equal(NoteBlockKind.Heading, b[0].Kind);
        Assert.Equal(1, b[0].Level);
        var runs = b[1].Runs;
        Assert.Contains(runs, r => r.Bold && r.Text == "bold");
        Assert.Contains(runs, r => r.Italic && r.Text == "it");
        Assert.Contains(runs, r => r.Code && r.Text == "code");
        Assert.Contains(runs, r => r.Link == "https://example.com" && r.Text == "a link");
        Assert.Equal(NoteBlockKind.Bullet, b[2].Kind);
        Assert.Equal(1, b[3].Level);
        Assert.True(b[4] is { Kind: NoteBlockKind.Task, Checked: true });
        Assert.True(b[5] is { Kind: NoteBlockKind.Task, Checked: false });
        Assert.True(b[6] is { Kind: NoteBlockKind.Numbered, Number: 3 });
        Assert.Equal(NoteBlockKind.Quote, b[7].Kind);
        Assert.Equal(new[] { "x = 1" }, b[8].Lines);
        Assert.Equal(NoteBlockKind.Rule, b[9].Kind);
        Assert.Single(NoteExport.Inline("snake_case_name stays"));
    }

    [Fact]
    public void Html_EscapesAndFormats()
    {
        var html = NoteExport.ToHtml(NoteExport.ParseMarkdown("# A <b>\n\n**x** & [l](javascript:alert(1))"), "T");
        Assert.Contains("<h1>A &lt;b&gt;</h1>", html);
        Assert.Contains("<strong>x</strong> &amp; ", html);
        Assert.DoesNotContain("javascript:", html);
    }

    [Fact]
    public void Docx_IsAWordDocumentWithHeadingStyles()
    {
        using var ms = new MemoryStream();
        NoteExport.ToDocx(NoteExport.ParseMarkdown("# Plan\n\nHello **world**\n\n- item"), ms, "Plan");
        ms.Position = 0;
        using var zip = new ZipArchive(ms);
        var doc = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
        Assert.Contains("Heading1", doc);
        Assert.Contains("world", doc);
        Assert.Contains("<w:b", doc);
        Assert.NotNull(zip.GetEntry("word/styles.xml"));
    }

    [Fact]
    public void MarkdownExport_WrapsCode()
    {
        Assert.Equal("hi", NoteExport.ToMarkdown("hi", "t", isMarkdown: true, "Markdown"));
        var code = NoteExport.ToMarkdown("int x;", "Main.cs", isMarkdown: false, "C#");
        Assert.Contains("```c#\nint x;\n```", code);
        Assert.Single(NoteExport.ParsePlain("a\nb", asCode: true));
        Assert.Equal(2, NoteExport.ParsePlain("a\nb", asCode: false).Count);
    }
}
