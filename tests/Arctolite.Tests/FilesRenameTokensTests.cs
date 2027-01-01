using Arctolite.Core.Files;

namespace Arctolite.Tests;

public class RenameTokenTests
{
    static RenameOptions O(Action<RenameOptions> set) { var o = new RenameOptions(); set(o); return o; }
    static readonly RenameMeta Meta = new(new DateTime(2024, 3, 9, 8, 7, 6), new DateTime(2020, 1, 2), new DateTime(2021, 7, 4, 13, 45, 10));

    [Fact]
    public void Pattern_fills_name_number_and_dates()
    {
        var o = O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{taken:yyyy-MM-dd} {name} {n:000}"; x.NumberStart = 1; x.NumberStep = 2; });
        Assert.Equal("2021-07-04 IMG_1 005.jpg", BatchRename.NewName("IMG_1.jpg", false, 2, o, Meta));
        o.Pattern = "{modified} {created:yyyy}";
        Assert.Equal("2024-03-09 2020.jpg", BatchRename.NewName("a.jpg", false, 0, o, Meta));
    }

    [Fact]
    public void Taken_falls_back_to_modified_and_colons_become_dots()
    {
        var o = O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{taken:HH:mm}"; });
        Assert.Equal("08.07.png", BatchRename.NewName("x.png", false, 0, o, Meta with { Taken = null }));
    }

    [Fact]
    public void Tokens_without_dates_stay_and_braces_escape()
    {
        var o = O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{{{name}}} {modified} {nope}"; });
        Assert.Equal("{a} {modified} {nope}.txt", BatchRename.NewName("a.txt", false, 0, o));
    }

    [Fact]
    public void Pattern_ext_token_and_keep_extension_off()
    {
        var o = O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{name}-{ext}"; x.KeepExtension = false; });
        Assert.Equal("report-pdf", BatchRename.NewName("report.pdf", false, 0, o));
        Assert.Equal("Docs", BatchRename.NewName("report.pdf", false, 0, O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{parent}"; x.KeepExtension = false; }), null, "Docs"));
    }

    [Fact]
    public void Extension_change_applies_to_files_not_folders()
    {
        var o = O(x => { x.Mode = RenameMode.AddText; x.Prefix = "new "; x.ChangeExtension = true; x.NewExtension = ".JPEG"; });
        Assert.Equal("new a.JPEG", BatchRename.NewName("a.jpg", false, 0, o));
        Assert.Equal("new b.v2", BatchRename.NewName("b.v2", true, 0, o));
        o.NewExtension = "";
        Assert.Equal("new a", BatchRename.NewName("a.jpg", false, 0, o));
    }

    [Fact]
    public void Tokens_work_in_prefix_and_replace()
    {
        Assert.Equal("2024-03-09 a.txt", BatchRename.NewName("a.txt", false, 0, O(x => { x.Mode = RenameMode.AddText; x.Prefix = "{modified} "; }), Meta));
        Assert.Equal("shot_2021.jpg", BatchRename.NewName("IMG.jpg", false, 0, O(x => { x.Mode = RenameMode.Replace; x.Find = "IMG"; x.ReplaceWith = "shot_{taken:yyyy}"; }), Meta));
    }

    [Fact]
    public void UsesDates_only_for_date_tokens()
    {
        Assert.False(O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{name} {n}"; }).UsesDates);
        Assert.True(O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{Taken}"; }).UsesDateTaken);
        Assert.False(O(x => { x.Mode = RenameMode.Number; x.Pattern = "{taken}"; }).UsesDates); // pattern isn't used in this mode
    }

    [Fact]
    public void Plan_uses_meta_and_finds_clashes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-tok");
        var items = new List<(string, bool)> { (Path.Combine(dir, "a.jpg"), false), (Path.Combine(dir, "b.jpg"), false) };
        var o = O(x => { x.Mode = RenameMode.Pattern; x.Pattern = "{taken}"; });
        var plans = BatchRename.Plan(items, o, _ => false, _ => Meta);
        Assert.All(plans, p => Assert.Equal("Two items would get this name.", p.Error));
        o.Pattern = "{taken} {n}";
        plans = BatchRename.Plan(items, o, _ => false, _ => Meta);
        Assert.Equal(new[] { "2021-07-04 01.jpg", "2021-07-04 02.jpg" }, plans.Select(p => p.NewName));
    }

    /// <summary>A tiny JPEG: SOI, then an APP1 Exif block with IFD0 → Exif IFD → DateTimeOriginal.</summary>
    static byte[] Jpeg(string date, bool bigEndian = false)
    {
        var tiff = new List<byte>();
        void U16(int v) { if (bigEndian) { tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); } else { tiff.Add((byte)v); tiff.Add((byte)(v >> 8)); } }
        void U32(int v) { if (bigEndian) { U16(v >> 16); U16(v & 0xFFFF); } else { U16(v & 0xFFFF); U16(v >> 16); } }
        tiff.AddRange(bigEndian ? "MM"u8.ToArray() : "II"u8.ToArray());
        U16(42); U32(8);
        U16(1); U16(0x8769); U16(4); U32(1); U32(26); U32(0);       // IFD0 at 8: one entry → Exif IFD at 26
        U16(1); U16(0x9003); U16(2); U32(20); U32(44); U32(0);      // Exif IFD at 26: DateTimeOriginal at 44
        tiff.AddRange(System.Text.Encoding.ASCII.GetBytes(date)); tiff.Add(0);
        var app1 = new List<byte> { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
        app1.AddRange(tiff);
        var jpg = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0, 0xFF, 0xE1, (byte)((app1.Count + 2) >> 8), (byte)(app1.Count + 2) };
        jpg.AddRange(app1);
        jpg.AddRange(new byte[] { 0xFF, 0xDA, 0, 2, 0xFF, 0xD9 });
        return jpg.ToArray();
    }

    [Fact]
    public void Exif_date_taken_from_jpeg_both_byte_orders()
    {
        Assert.Equal(new DateTime(2021, 7, 4, 13, 45, 10), ExifDate.TryRead(Jpeg("2021:07:04 13:45:10")));
        Assert.Equal(new DateTime(1999, 12, 31, 23, 59, 58), ExifDate.TryRead(Jpeg("1999:12:31 23:59:58", bigEndian: true)));
    }

    [Fact]
    public void Exif_rejects_junk()
    {
        Assert.Null(ExifDate.TryRead(Jpeg("0000:00:00 00:00:00")));
        Assert.Null(ExifDate.TryRead(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0, 0, 0, 0 }));
        var cut = Jpeg("2021:07:04 13:45:10");
        Assert.Null(ExifDate.TryRead(cut.AsSpan(0, 30)));
    }

    [Fact]
    public void Exif_reads_a_file()
    {
        var f = Path.Combine(Path.GetTempPath(), "arct-exif-" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(f, Jpeg("2022:02:22 22:22:22"));
        try { Assert.Equal(new DateTime(2022, 2, 22, 22, 22, 22), ExifDate.TryRead(f)); }
        finally { File.Delete(f); }
    }
}
