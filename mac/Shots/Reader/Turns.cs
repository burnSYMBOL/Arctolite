using System.Buffers.Binary;
using System.Text;
using Arctolite.Core.Apps.Reader;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Reader;
using Avalonia.Headless;

namespace Arctolite.Checks;

/// <summary>Page turns in every kind of book (are there really pictures in between?), Kindle books, and moving about in a comic.</summary>
static partial class Checks
{
    /// <summary>A minimal MOBI 6 book: PalmDOC header, MOBI header, EXTH (author, title, cover), text records with trailing entries, a picture.</summary>
    static byte[] Kindle(string html, byte[] picture, int encryption = 0, int compression = 2, int version = 6)
    {
        var text = Encoding.UTF8.GetBytes(html);
        var textRecs = new List<byte[]>();
        const int extraFlags = 0b11; // multibyte + one trailing entry
        for (int i = 0; i < text.Length; i += 4096)
        {
            var chunk = text[i..Math.Min(text.Length, i + 4096)];
            var body = compression == 2 ? PalmDoc.Compress(chunk) : chunk;
            textRecs.Add(body.Concat(new byte[] { 0x00 }).Concat(new byte[] { 0xAA, 0xBB, 0x83 }).ToArray());
        }
        int firstImage = 1 + textRecs.Count;
        var exth = new MemoryStream();
        void Exth(int type, byte[] data)
        {
            var b = new byte[8 + data.Length];
            BinaryPrimitives.WriteUInt32BigEndian(b, (uint)type);
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), (uint)b.Length);
            data.CopyTo(b, 8);
            exth.Write(b);
        }
        Exth(100, Encoding.UTF8.GetBytes("Kay Kindle"));
        Exth(503, Encoding.UTF8.GetBytes("The Kindle One"));
        var cover = new byte[4];
        Exth(201, cover);
        var exthBody = exth.ToArray();
        const int headerLength = 0xE8;
        var rec0 = new byte[16 + headerLength + 12 + exthBody.Length + 16];
        var r = rec0.AsSpan();
        BinaryPrimitives.WriteUInt16BigEndian(r, (ushort)compression);
        BinaryPrimitives.WriteUInt32BigEndian(r[4..], (uint)text.Length);
        BinaryPrimitives.WriteUInt16BigEndian(r[8..], (ushort)textRecs.Count);
        BinaryPrimitives.WriteUInt16BigEndian(r[10..], 4096);
        BinaryPrimitives.WriteUInt16BigEndian(r[12..], (ushort)encryption);
        "MOBI"u8.CopyTo(r[16..]);
        BinaryPrimitives.WriteUInt32BigEndian(r[20..], headerLength);
        BinaryPrimitives.WriteUInt32BigEndian(r[24..], 2);
        BinaryPrimitives.WriteUInt32BigEndian(r[28..], 65001);
        BinaryPrimitives.WriteUInt32BigEndian(r[36..], (uint)version);
        BinaryPrimitives.WriteUInt32BigEndian(r[80..], (uint)firstImage);
        BinaryPrimitives.WriteUInt32BigEndian(r[108..], (uint)firstImage);
        BinaryPrimitives.WriteUInt32BigEndian(r[128..], 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(r[0xF2..], extraFlags);
        int at = 16 + headerLength;
        "EXTH"u8.CopyTo(r[at..]);
        BinaryPrimitives.WriteUInt32BigEndian(r[(at + 4)..], (uint)(12 + exthBody.Length));
        BinaryPrimitives.WriteUInt32BigEndian(r[(at + 8)..], 3);
        exthBody.CopyTo(rec0, at + 12);
        var name = "Emma (full name)"u8.ToArray();
        int nameAt = at + 12 + exthBody.Length;
        Array.Resize(ref rec0, nameAt + name.Length + 2);
        name.CopyTo(rec0, nameAt);
        BinaryPrimitives.WriteUInt32BigEndian(rec0.AsSpan(84), (uint)nameAt);
        BinaryPrimitives.WriteUInt32BigEndian(rec0.AsSpan(88), (uint)name.Length);

        var records = new List<byte[]> { rec0 };
        records.AddRange(textRecs);
        records.Add(picture);
        int headerSize = 78 + records.Count * 8 + 2;
        var file = new MemoryStream();
        var hdr = new byte[headerSize];
        Encoding.ASCII.GetBytes("Kindle").CopyTo(hdr, 0);
        "BOOK"u8.CopyTo(hdr.AsSpan(60));
        "MOBI"u8.CopyTo(hdr.AsSpan(64));
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(76), (ushort)records.Count);
        int offset = headerSize;
        for (int i = 0; i < records.Count; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(78 + i * 8), (uint)offset);
            offset += records[i].Length;
        }
        file.Write(hdr);
        foreach (var rec in records) file.Write(rec);
        return file.ToArray();
    }

    static readonly string[] Names = ["slide", "curl", "none"];
    /// <summary>Goes to the next page and counts the different pictures seen on the way.</summary>
    static async Task<int> Turning(string kind, int how)
    {
        S.PageTurn = how; R.ApplyFor(); await D.Pump(900); if (R.View is WebBookView) await Page($"t-{kind}-{Names[how]}-0"); var seen = new HashSet<int>(); async Task Look() { if (R.View is WebBookView w) { var t = w.Pane.Draw(); await D.Until(() => t.IsCompleted); } AvaloniaHeadlessPlatform.ForceRenderTimerTick(); using var f = D.W.CaptureRenderedFrame()!; using var s = new MemoryStream(); f.Save(s); var h = new HashCode(); h.AddBytes(s.ToArray()); if (seen.Add(h.ToHashCode()) && seen.Count is 3 or 5) File.WriteAllBytes(Path.Combine(D.Dir, $"t-{kind}-{Names[how]}-{seen.Count}.png"), s.ToArray()); }
        await Look(); Mover.Slow = 12; D.W.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.None, null); D.W.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.None, null); for (int i = 0; i < 14; i++) { await Look(); await Task.Delay(40); } Mover.Slow = 1; await D.Pump(6500); await Look(); return seen.Count;
    }

    static async Task Turns()
    {
        S.Scroll = false; S.PdfScroll = false; S.ComicGuided = false; S.ComicSpreads = 1; S.ComicFit = 0; S.ComicRtl = false;
        var words = string.Concat(Enumerable.Range(0, 60).Select(i => $"<p>{Books.Line(i, 45)}</p>")); var pic = Books.Png(300, 200, c => c.Clear(SkiaSharp.SKColors.SeaGreen));
        Make("old.mobi", Kindle($"<html><head></head><body><h1>Chapter A</h1><p><img recindex=\"00001\"/></p>{words}<mbp:pagebreak/><h1>Chapter B</h1>{words}</body></html>", pic));
        Make("new.azw3", Kindle($"<?xml version=\"1.0\"?><html><head></head><body></body></html><div><h1>Part One</h1><p><img src=\"kindle:embed:0001?mime=image/png\"/></p>{words}</div><html><head></head><body></body></html><h1>Part Two</h1>{words}", pic, version: 8));
        Books.Epub(At("turn.epub"), "Turning", Books.Chapter(1, 40), Books.Chapter(2, 10)); Keep(At("turn.epub")); Make("turn.pdf", Books.Pdf(8, "Turning")); Books.Zip(At("turn.cbz"), Enumerable.Range(1, 6).Select(i => ($"p{i}.png", (object)Books.ComicPage(i))).ToArray()); Keep(At("turn.cbz"));
        foreach (var f in new[] { "old.mobi", "new.azw3", "turn.epub", "turn.pdf", "turn.cbz" }.Where(f => Environment.GetEnvironmentVariable("BOOKS") is not { } b || b.Split(',').Contains(f)))
        {
            await Open(At(f)); if (f is "old.mobi" or "new.azw3") { D.Is((await Js("document.body.textContent")).Contains(Books.Line(1, 45)), f + " shows its words"); D.Is(await Js("[...document.images].filter(i=>i.naturalWidth==300).length") == "1", f + " shows its picture", await Js("[...document.images].map(i=>i.src+' '+i.naturalWidth).join()")); await Page("t-" + f); }
            for (int how = 0; how < 3; how++) { int n = await Turning(f.Replace('.', '-'), how); D.Is(how == 2 ? n <= 3 : R.View is WebBookView && how == 0 ? n >= 3 : n >= 5, $"{f}: page turn “{Names[how]}”", n + " different pictures"); }
        }
        // A comic: zoomed in, a drag moves the page with the pointer; the guided camera glides.
        S.PageTurn = 0; await Open(At("turn.cbz")); await D.Key(Key.OemPlus, Cmd); await D.Key(Key.OemPlus, Cmd); await D.Key(Key.OemPlus, Cmd); await D.Pump(700); double z = C.Zoom; int page = C.Place.Page; var a = await Shot(); var at = In(C.Face, 0.5, 0.5); D.W.MouseDown(at, MouseButton.Left); var pans = new HashSet<string>(); for (int i = 1; i <= 8; i++) { D.W.MouseMove(at - new Vector(i * 14, i * 14)); await D.Pump(30); pans.Add(C.CameraAt); } D.W.MouseUp(at - new Vector(112, 112), MouseButton.Left); await D.Pump(500);
        D.Is(pans.Count >= 7 && C.Place.Page == page && Math.Abs(C.Zoom - z) < 0.01 && !Same(a, await Shot()), "zoomed in, a drag pans the comic and stays on the page", $"{pans.Count} places at {z:0.0}×"); await D.Pic("t-pan"); await D.Key(Key.D0, Cmd); await D.Pump(500);
        await D.Key(Key.G); await D.Until(() => C.Frames == 4 && C.Frame == 0, 5000); await D.Pump(1500); var glide = new HashSet<string>(); Mover.Slow = 3; D.W.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.None, null); D.W.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.None, null); for (int i = 0; i < 25; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); glide.Add(C.CameraAt); if (i == 8) await D.Pic("t-glide", 0); await D.Pump(20); } Mover.Slow = 1; await D.Pump(2500); D.Is(C.Frame == 1 && glide.Count >= 8, "the guided camera glides to the next panel", glide.Count + " places on the way, panel " + (C.Frame + 1)); await D.Pic("t-panel2"); S.ComicGuided = false;
    }
}
