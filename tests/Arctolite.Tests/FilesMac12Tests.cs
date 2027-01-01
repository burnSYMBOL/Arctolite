using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Arctolite.Core.Files;

namespace Arctolite.Tests;

/// <summary>What Arctolite Files 1.2 for the Mac added to Core: Finder's notes, zips with a password, the wider smart folders.</summary>
public class FilesMac12Tests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("arct-files12").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ── .DS_Store ──

    static void U(List<byte> l, uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); l.AddRange(b); }
    static byte[] Words(string name, string id, string text) { var l = new List<byte>(); U(l, (uint)name.Length); l.AddRange(Encoding.BigEndianUnicode.GetBytes(name)); l.AddRange(Encoding.ASCII.GetBytes(id + "ustr")); U(l, (uint)text.Length); l.AddRange(Encoding.BigEndianUnicode.GetBytes(text)); return [.. l]; }
    static byte[] Blob(string name, string id, int size) { var l = new List<byte>(); U(l, (uint)name.Length); l.AddRange(Encoding.BigEndianUnicode.GetBytes(name)); l.AddRange(Encoding.ASCII.GetBytes(id + "blob")); U(l, (uint)size); l.AddRange(new byte[size]); return [.. l]; }
    /// <summary>A file as Finder writes it: a header, the list of blocks, a tree with one page above two.</summary>
    static byte[] Store(byte[][] left, byte[] middle, byte[][] right)
    {
        var f = new byte[4 + 0x8000]; void At(int offset, List<byte> l) => l.CopyTo(f, 4 + offset);
        var head = new List<byte>(); U(head, 0x42756431); U(head, 0x2000); U(head, 0x800); U(head, 0x2000); At(0, head); f[3] = 1;
        var root = new List<byte>(); U(root, 5); U(root, 0); uint[] blocks = [0x2000 | 11, 0x20 | 5, 0x1000 | 12, 0x3000 | 12, 0x4000 | 12]; for (int i = 0; i < 256; i++) U(root, i < 5 ? blocks[i] : 0); U(root, 1); root.Add(4); root.AddRange("DSDB"u8.ToArray()); U(root, 1); for (int i = 0; i < 32; i++) U(root, 0); At(0x2000, root);
        var tree = new List<byte>(); U(tree, 2); U(tree, 1); U(tree, (uint)(left.Length + right.Length + 1)); U(tree, 3); U(tree, 0x1000); At(0x20, tree);
        var top = new List<byte>(); U(top, 4); U(top, 1); U(top, 3); top.AddRange(middle); At(0x1000, top);
        void Leaf(int at, byte[][] rows) { var l = new List<byte>(); U(l, 0); U(l, (uint)rows.Length); foreach (var r in rows) l.AddRange(r); At(at, l); } Leaf(0x3000, left); Leaf(0x4000, right); return f;
    }

    [Fact]
    public void FindersNotesSayWhereThingsInTheTrashCameFrom()
    {
        var f = Store([Blob("Brief.txt", "Iloc", 16), Words("Brief.txt", "ptbL", "Users/me/Documents/"), Words("Brief.txt", "ptbN", "Brief.txt")], Words("Foto 14.02.11.jpg", "ptbL", "Users/me/Pictures/"), [Words("Foto 14.02.11.jpg", "ptbN", "Foto.jpg"), Words("Über.txt", "ptbL", ""), Words("Über.txt", "ptbN", "Über.txt")]);
        Assert.Equal(7, DsStore.Read(f).Count); var o = DsStore.Origins(f);
        Assert.Equal(("Users/me/Documents/", "Brief.txt"), o["brief.txt"]); Assert.Equal(("Users/me/Pictures/", "Foto.jpg"), o["Foto 14.02.11.jpg"]); Assert.True(o.ContainsKey("U\u0308ber.txt".Normalize()));
    }

    [Fact]
    public void BrokenNotesGiveNothingAndNeverThrow()
    {
        Assert.Empty(DsStore.Read([])); Assert.Empty(DsStore.Read(new byte[100])); var f = Store([Words("a", "ptbL", "x/")], Words("b", "ptbL", "y/"), [Words("c", "ptbL", "z/")]); var r = new Random(5);
        for (int i = 0; i < 2000; i++) { var g = (byte[])f.Clone(); for (int k = 0; k < 6; k++) g[r.Next(g.Length > 0x5000 ? 0x4100 : g.Length)] = (byte)r.Next(256); DsStore.Read(g); DsStore.Read(g[..r.Next(g.Length)]); }
    }

    // ── zips with a password ──

    string Locked(string password, params (string Path, byte[]? Data)[] files) { var p = Path.Combine(_dir, Guid.NewGuid().ToString("N")[..8] + ".zip"); using (var f = File.Create(p)) LockedZip.Write(f, files.Select(x => new LockedZip.Item(x.Path, x.Data is null, new DateTime(2026, 12, 31, 14, 30, 8), x.Data is null ? null : () => new MemoryStream(x.Data))), password); return p; }

    [Fact]
    public void ALockedZipOpensWithItsPasswordOnly()
    {
        var big = new byte[3_000_001]; new Random(1).NextBytes(big); var zip = Locked("pässwörd 1", ("Folder", null), ("Folder/ü.txt", Encoding.UTF8.GetBytes("hello hello hello")), ("big.bin", big), ("empty", []));
        var l = ArchiveFiles.List(zip); Assert.True(l.Encrypted); Assert.Equal(3, l.Files); Assert.Contains(l.Entries, e => e.Path == "Folder/ü.txt" && e.Size == 17);
        var to = Path.Combine(_dir, "out"); ArchiveFiles.Extract(zip, to, null, "", null, default, out _, null, "pässwörd 1"); Assert.Equal("hello hello hello", File.ReadAllText(Path.Combine(to, "Folder/ü.txt"))); Assert.Equal(big, File.ReadAllBytes(Path.Combine(to, "big.bin"))); Assert.Equal(0, new FileInfo(Path.Combine(to, "empty")).Length);
        Assert.ThrowsAny<Exception>(() => ArchiveFiles.Extract(zip, Path.Combine(_dir, "no"), null, "", null, default, out _, null, "wrong"));
    }

    [Fact]
    public void AnotherProgramCanOpenTheLockedZip()
    {
        if (!File.Exists("/usr/bin/bsdtar")) return; var zip = Locked("Geheim", ("a/b.txt", "text"u8.ToArray()), ("c.txt", new byte[70_000]));
        var i = new ProcessStartInfo("/usr/bin/bsdtar") { RedirectStandardError = true }; foreach (var a in new[] { "-x", "-f", zip, "-C", _dir, "--passphrase", "Geheim" }) i.ArgumentList.Add(a); using var p = Process.Start(i)!; var err = p.StandardError.ReadToEnd(); p.WaitForExit(); Assert.True(p.ExitCode == 0, err); Assert.Equal("text", File.ReadAllText(Path.Combine(_dir, "a/b.txt"))); Assert.Equal(70_000, new FileInfo(Path.Combine(_dir, "c.txt")).Length);
    }

    // ── smart folders ──

    [Fact]
    public void SmartFoldersWithWordsInAnyOrder()
    {
        var f = new SmartFolder { NameContains = "tax 2026", AnyOrder = true }; Assert.True(SmartFolders.Matches(f, new("/x/2026 Täx return.pdf", false, 1, DateTime.Now, 0), DateTime.Now, 0)); Assert.False(SmartFolders.Matches(f, new("/x/Tax 2025.pdf", false, 1, DateTime.Now, 0), DateTime.Now, 0)); f.AnyOrder = false; Assert.False(SmartFolders.Matches(f, new("/x/2026 Tax return.pdf", false, 1, DateTime.Now, 0), DateTime.Now, 0));
        Assert.Contains("“rent” in the text", SmartFolders.Describe(new SmartFolder { TextContains = "rent" }));
    }

    // ── servers ──

    [Theory]
    [InlineData("nas", "smb://nas")] [InlineData(@"\\nas\films", "smb://nas/films")] [InlineData("//nas/My Films", "smb://nas/My%20Films")] [InlineData("SMB://nas/a%20b/", "smb://nas/a%20b/")] [InlineData("https://cloud.example.com/remote.php/dav", "https://cloud.example.com/remote.php/dav")]
    [InlineData("webdavs://x.org/", "https://x.org")] [InlineData("ftp://me:secret@ftp.x.org:2121/pub", "ftp://me@ftp.x.org:2121/pub")] [InlineData(" cifs://10.0.0.4 ", "smb://10.0.0.4")] [InlineData("smb://[fe80::1]:445/x", "smb://[fe80::1]:445/x")]
    public void AddressesAreReadTheWayPeopleTypeThem(string typed, string url) { var (u, p) = ServerAddress.Read(typed); Assert.Null(p); Assert.Equal(url, u); }

    [Theory]
    [InlineData("")] [InlineData("sftp://x")] [InlineData("gopher://x")] [InlineData("smb://")] [InlineData("a b")] [InlineData("nas:port")] [InlineData("smb://nas:99999/x")]
    public void NoAddressSaysWhy(string typed) { var (u, p) = ServerAddress.Read(typed); Assert.Null(u); Assert.False(string.IsNullOrEmpty(p)); }

    [Fact] public void ServersHaveAName() { Assert.Equal("My Films on nas", ServerAddress.Title("smb://nas/My%20Films")); Assert.Equal("nas", ServerAddress.Title("smb://nas")); }
}
