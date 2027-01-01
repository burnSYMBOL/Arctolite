using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Arctolite.Core.Files;

/// <summary>
/// Makes zips with a password: AES with 256 bits, the way WinZip, 7-Zip, Keka and The Unarchiver do it (AE-2). What is in
/// the files is locked; their names and sizes can be seen without the password, as in every zip.
/// </summary>
public static class LockedZip
{
    /// <summary>Something to put in: a file, or a folder (no <paramref name="Open"/>), by its path in the zip.</summary>
    public sealed record Item(string Path, bool IsFolder, DateTime Modified, Func<Stream>? Open, uint Mode = 0, bool IsLink = false);

    const int SaltSize = 16, Rounds = 1000; const ushort Method = 99, Flags = 0x801; // locked, names in UTF-8

    /// <param name="to">A new, empty file (it is gone back in to fill in the sizes).</param>
    /// <param name="moved">Gets how many bytes were read, again and again.</param>
    public static void Write(Stream to, IEnumerable<Item> items, string password, Action<long>? moved = null, CancellationToken stop = default)
    {
        if (password.Length == 0) throw new ArgumentException("A password is needed."); var list = new List<(Item I, byte[] Name, long At, long Packed, long Size, bool Locked)>(); var pw = Encoding.UTF8.GetBytes(password); long at = 0;
        void Put(ReadOnlySpan<byte> b) { to.Write(b); at += b.Length; }
        foreach (var i in items)
        {
            stop.ThrowIfCancellationRequested(); var name = Encoding.UTF8.GetBytes(i.Path.TrimEnd('/') + (i.IsFolder ? "/" : "")); if (name.Length > 65535) throw new IOException("A name is too long for a zip."); long start = at; bool locked = !i.IsFolder && i.Open is not null; var (t, d) = Dos(i.Modified);
            // The sizes aren't known yet: they're filled in after the file, as 64-bit numbers.
            Put(Header(name, locked, t, d)); if (!locked) { list.Add((i, name, start, 0, 0, false)); continue; }
            var salt = RandomNumberGenerator.GetBytes(SaltSize); var keys = Rfc2898DeriveBytes.Pbkdf2(pw, salt, Rounds, HashAlgorithmName.SHA1, 66); long before = at, size; Put(salt); Put(keys.AsSpan(64, 2));
            using (var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, keys.AsSpan(32, 32)))
            {
                using var lockIt = new Counter(keys[..32]); var outer = new Sink(b => { lockIt.Turn(b); mac.AppendData(b); Put(b); }); size = 0;
                using (var from = i.Open!()) using (var pack = new DeflateStream(outer, CompressionLevel.Optimal, true)) { var buf = new byte[1 << 17]; int n; while ((n = from.Read(buf)) > 0) { stop.ThrowIfCancellationRequested(); pack.Write(buf, 0, n); size += n; moved?.Invoke(n); } }
                Put(mac.GetHashAndReset().AsSpan(0, 10));
            }
            long packed = at - before; var sizes = new byte[16]; BinaryPrimitives.WriteInt64LittleEndian(sizes, size); BinaryPrimitives.WriteInt64LittleEndian(sizes.AsSpan(8), packed); to.Position = start + 30 + name.Length + Aes.Length + 4; to.Write(sizes); to.Position = at; list.Add((i, name, start, packed, size, true)); CryptographicOperations.ZeroMemory(keys);
        }
        long dir = at;
        foreach (var (i, name, start, packed, size, locked) in list)
        {
            var (t, d) = Dos(i.Modified); var extra = new MemoryStream(); if (locked) extra.Write(Aes); { var z = new byte[28]; z[0] = 1; z[2] = 24; BinaryPrimitives.WriteInt64LittleEndian(z.AsSpan(4), size); BinaryPrimitives.WriteInt64LittleEndian(z.AsSpan(12), packed); BinaryPrimitives.WriteInt64LittleEndian(z.AsSpan(20), start); extra.Write(z); }
            var h = new byte[46]; var s = h.AsSpan(); BinaryPrimitives.WriteUInt32LittleEndian(s, 0x02014b50); W(s, 4, 3 << 8 | 51); W(s, 6, 51); W(s, 8, locked ? Flags : 0x800); W(s, 10, locked ? Method : 0); W(s, 12, t); W(s, 14, d); BinaryPrimitives.WriteUInt32LittleEndian(s[20..], uint.MaxValue); BinaryPrimitives.WriteUInt32LittleEndian(s[24..], uint.MaxValue); W(s, 28, name.Length); W(s, 30, (int)extra.Length);
            uint mode = i.IsFolder ? 0x4000u | (i.Mode == 0 ? 0x1EDu : i.Mode & 0xFFF) : (i.IsLink ? 0xA000u : 0x8000u) | (i.Mode == 0 ? 0x1A4u : i.Mode & 0xFFF); BinaryPrimitives.WriteUInt32LittleEndian(s[38..], mode << 16 | (i.IsFolder ? 16u : 0)); BinaryPrimitives.WriteUInt32LittleEndian(s[42..], uint.MaxValue); Put(h); Put(name); Put(extra.ToArray());
        }
        long dirSize = at - dir, end = at; var e64 = new byte[56 + 20 + 22]; var e = e64.AsSpan(); BinaryPrimitives.WriteUInt32LittleEndian(e, 0x06064b50); BinaryPrimitives.WriteInt64LittleEndian(e[4..], 44); W(e, 12, 3 << 8 | 51); W(e, 14, 51); BinaryPrimitives.WriteInt64LittleEndian(e[24..], list.Count); BinaryPrimitives.WriteInt64LittleEndian(e[32..], list.Count); BinaryPrimitives.WriteInt64LittleEndian(e[40..], dirSize); BinaryPrimitives.WriteInt64LittleEndian(e[48..], dir);
        BinaryPrimitives.WriteUInt32LittleEndian(e[56..], 0x07064b50); BinaryPrimitives.WriteInt64LittleEndian(e[64..], end); BinaryPrimitives.WriteInt32LittleEndian(e[72..], 1); BinaryPrimitives.WriteUInt32LittleEndian(e[76..], 0x06054b50); W(e, 84, Math.Min(list.Count, 0xFFFF)); W(e, 86, Math.Min(list.Count, 0xFFFF)); BinaryPrimitives.WriteUInt32LittleEndian(e[88..], (uint)Math.Min(dirSize, uint.MaxValue)); BinaryPrimitives.WriteUInt32LittleEndian(e[92..], (uint)Math.Min(dir, uint.MaxValue)); Put(e64); to.Flush();
    }
    static void W(Span<byte> s, int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(s[at..], (ushort)v);
    /// <summary>The field that says "AES, 256 bits, AE-2, packed with deflate".</summary>
    static readonly byte[] Aes = [0x01, 0x99, 7, 0, 2, 0, (byte)'A', (byte)'E', 3, 8, 0];
    static byte[] Header(byte[] name, bool locked, int time, int date)
    {
        int extra = locked ? Aes.Length + 20 : 0; var h = new byte[30 + name.Length + extra]; var s = h.AsSpan(); BinaryPrimitives.WriteUInt32LittleEndian(s, 0x04034b50); W(s, 4, 51); W(s, 6, locked ? Flags : 0x800); W(s, 8, locked ? Method : 0); W(s, 10, time); W(s, 12, date);
        if (locked) { BinaryPrimitives.WriteUInt32LittleEndian(s[18..], uint.MaxValue); BinaryPrimitives.WriteUInt32LittleEndian(s[22..], uint.MaxValue); } W(s, 26, name.Length); W(s, 28, extra); name.CopyTo(h, 30); if (locked) { Aes.CopyTo(h, 30 + name.Length); h[30 + name.Length + Aes.Length] = 1; h[30 + name.Length + Aes.Length + 2] = 16; } return h;
    }
    static (int, int) Dos(DateTime t) { if (t.Year < 1980) t = new(1980, 1, 1); if (t.Year > 2107) t = new(2107, 12, 31); return (t.Hour << 11 | t.Minute << 5 | t.Second / 2, (t.Year - 1980) << 9 | t.Month << 5 | t.Day); }

    /// <summary>AES in the counting way zips want: the number of the block, smallest part first, from 1.</summary>
    sealed class Counter : IDisposable
    {
        readonly Aes _aes = System.Security.Cryptography.Aes.Create(); readonly byte[] _pad = new byte[4096], _count = new byte[4096]; int _at = 4096; long _n = 1;
        public Counter(byte[] key) => _aes.Key = key;
        public void Turn(Span<byte> b) { for (int i = 0; i < b.Length; i++) { if (_at == _pad.Length) { for (int k = 0; k < _count.Length; k += 16) BinaryPrimitives.WriteInt64LittleEndian(_count.AsSpan(k), _n++); _aes.EncryptEcb(_count, _pad, PaddingMode.None); _at = 0; } b[i] ^= _pad[_at++]; } }
        public void Dispose() => _aes.Dispose();
    }
    delegate void Took(Span<byte> b);
    sealed class Sink(Took took) : Stream
    {
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin w) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => took(b.AsSpan(o, c).ToArray()); public override void Write(ReadOnlySpan<byte> b) => took(b.ToArray());
    }
}
