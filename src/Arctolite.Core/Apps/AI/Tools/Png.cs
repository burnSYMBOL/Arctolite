using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>A minimal PNG writer (8-bit grey or RGB, no filtering, zlib via <see cref="ZLibStream"/>).</summary>
public static class Png
{
    static readonly uint[] CrcTable = MakeTable();

    static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    public static uint Crc32(ReadOnlySpan<byte> data, uint crc = 0xFFFFFFFFu)
    {
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    /// <summary>Encodes pixels: 1 byte per pixel (grey) or 3 (RGB), rows top to bottom.</summary>
    public static byte[] Encode(int width, int height, byte[] pixels, bool rgb)
    {
        int bpp = rgb ? 3 : 1;
        if (pixels.Length != width * height * bpp) throw new ArgumentException("Pixel buffer size doesn't match.");
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0); // filter: none
                z.Write(pixels, y * width * bpp, width * bpp);
            }
        }
        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; ihdr[9] = (byte)(rgb ? 2 : 0); ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint crc = Crc32(data, Crc32(t)) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    /// <summary>A black-on-white image of a module matrix (QR code), <paramref name="scale"/> pixels a module, with a quiet zone.</summary>
    public static byte[] FromModules(bool[,] modules, int scale = 8, int quiet = 4)
    {
        int n = modules.GetLength(0), m = modules.GetLength(1);
        int w = (m + quiet * 2) * scale, h = (n + quiet * 2) * scale;
        var px = new byte[w * h];
        Array.Fill(px, (byte)255);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < m; x++)
                if (modules[y, x])
                    for (int dy = 0; dy < scale; dy++)
                        px.AsSpan(((y + quiet) * scale + dy) * w + (x + quiet) * scale, scale).Clear();
        return Encode(w, h, px, rgb: false);
    }

    /// <summary>A solid swatch of one colour.</summary>
    public static byte[] Swatch(byte r, byte g, byte b, int size = 48)
    {
        var px = new byte[size * size * 3];
        for (int i = 0; i < px.Length; i += 3) { px[i] = r; px[i + 1] = g; px[i + 2] = b; }
        return Encode(size, size, px, rgb: true);
    }
}
