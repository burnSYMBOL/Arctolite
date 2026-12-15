using System.Buffers.Binary;
using System.Text;

namespace Arctolite.Core.Apps.AI;

/// <summary>The DLLs a Windows PE file (exe or dll) imports: its machine, static imports and delay-loaded imports.</summary>
public sealed record PeImportTable(ushort Machine, bool Is64, IReadOnlyList<string> Imports, IReadOnlyList<string> DelayImports);

/// <summary>
/// A tiny, managed reader of a PE file's import directory (and delay-load directory), so Arctolite can tell exactly
/// which DLL llama-server can't find, on any OS and without loading anything. A start that fails at load time only
/// gives an NTSTATUS exit code, and that code is not reliable (3.16.2 showed "access denied, 0xC0000022" on a PC
/// that was really missing the Visual C++ runtime); the import tables are. Malformed input returns null, never throws.
/// Tested with hand-built PE images in PeImportsTests.
/// </summary>
public static class PeImports
{
    public const ushort MachineI386 = 0x014C, MachineAmd64 = 0x8664, MachineArm64 = 0xAA64;
    const int MaxImports = 4096;
    const int MaxFileBytes = 512 * 1024 * 1024;

    /// <summary>Reads the import tables of a PE file on disk (null when it isn't one, is damaged or can't be read).</summary>
    public static PeImportTable? ReadFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 64 || info.Length > MaxFileBytes) return null;
            return Read(File.ReadAllBytes(path));
        }
        catch (Exception) { return null; }
    }

    /// <summary>Reads the import tables of a PE image in memory (the raw file bytes).</summary>
    public static PeImportTable? Read(ReadOnlySpan<byte> pe)
    {
        try { return ReadCore(pe); }
        catch (Exception) { return null; } // any out-of-range read in a damaged file: not a usable PE
    }

    static PeImportTable? ReadCore(ReadOnlySpan<byte> pe)
    {
        if (pe.Length < 64 || pe[0] != (byte)'M' || pe[1] != (byte)'Z') return null;
        int nt = (int)U32(pe, 0x3C);
        if (nt <= 0 || nt > pe.Length - 24) return null;
        if (U32(pe, nt) != 0x00004550) return null; // "PE\0\0"
        int fileHeader = nt + 4;
        ushort machine = U16(pe, fileHeader);
        int sections = U16(pe, fileHeader + 2);
        int optSize = U16(pe, fileHeader + 16);
        int opt = fileHeader + 20;
        if (optSize < 2 || opt + optSize > pe.Length) return null;
        ushort magic = U16(pe, opt);
        bool is64;
        int dirCountAt, dirsAt;
        ulong imageBase;
        switch (magic)
        {
            case 0x10B: is64 = false; dirCountAt = opt + 92; dirsAt = opt + 96; imageBase = U32(pe, opt + 28); break;
            case 0x20B: is64 = true; dirCountAt = opt + 108; dirsAt = opt + 112; imageBase = U64(pe, opt + 24); break;
            default: return null;
        }
        if (dirCountAt + 4 > opt + optSize) return null;
        int dirCount = (int)Math.Min(U32(pe, dirCountAt), 16u);
        var secs = new List<(uint Va, uint VSize, uint Raw, uint RawSize)>();
        int secAt = opt + optSize;
        if (sections > 96 || secAt + sections * 40 > pe.Length) return null;
        for (int i = 0; i < sections; i++)
        {
            int s = secAt + i * 40;
            secs.Add((U32(pe, s + 12), U32(pe, s + 8), U32(pe, s + 20), U32(pe, s + 16)));
        }

        int len = pe.Length, optEnd = opt + optSize;
        int Offset(uint rva) => RvaToOffset(secs, rva, len);

        var imports = new List<string>();
        var (impRva, _) = DataDir(pe, dirCount, dirsAt, optEnd, 1);
        if (impRva != 0)
        {
            int at = Offset(impRva);
            if (at < 0) return null;
            for (int i = 0; i < MaxImports; i++, at += 20)
            {
                if (at + 20 > pe.Length) return null;
                uint lookup = U32(pe, at), nameRva = U32(pe, at + 12), thunk = U32(pe, at + 16);
                if (lookup == 0 && nameRva == 0 && thunk == 0) break;
                if (nameRva == 0) continue;
                if (Name(pe, Offset(nameRva)) is { } n) Add(imports, n);
            }
        }

        var delay = new List<string>();
        var (delayRva, _) = DataDir(pe, dirCount, dirsAt, optEnd, 13);
        if (delayRva != 0)
        {
            int at = Offset(delayRva);
            for (int i = 0; at >= 0 && i < MaxImports; i++, at += 32)
            {
                if (at + 32 > pe.Length) break;
                uint attributes = U32(pe, at), name = U32(pe, at + 4);
                bool empty = true;
                for (int k = 0; k < 32; k += 4) if (U32(pe, at + k) != 0) { empty = false; break; }
                if (empty || name == 0) break;
                // Old (VC6) descriptors hold virtual addresses instead of RVAs (attribute bit 0 clear).
                uint rva = (attributes & 1) == 0 && name >= imageBase ? (uint)(name - imageBase) : name;
                if (Name(pe, Offset(rva)) is { } n) Add(delay, n);
            }
        }
        return new PeImportTable(machine, is64, imports, delay);
    }

    static int RvaToOffset(List<(uint Va, uint VSize, uint Raw, uint RawSize)> secs, uint rva, int length)
    {
        foreach (var (va, vsize, raw, rawSize) in secs)
        {
            uint size = Math.Max(vsize, rawSize);
            if (rva >= va && rva - va < size)
            {
                uint off = rva - va;
                if (off >= rawSize) return -1; // in the section's zero-filled tail: no bytes on disk
                long at = (long)raw + off;
                return at < length ? (int)at : -1;
            }
        }
        // Headers are mapped at RVA 0 too.
        return (secs.Count == 0 || rva < secs.Min(x => x.Va)) && rva < length ? (int)rva : -1;
    }

    static (uint Rva, uint Size) DataDir(ReadOnlySpan<byte> pe, int dirCount, int dirsAt, int optEnd, int index) =>
        index < dirCount && dirsAt + index * 8 + 8 <= optEnd ? (U32(pe, dirsAt + index * 8), U32(pe, dirsAt + index * 8 + 4)) : (0, 0);

    static void Add(List<string> list, string name)
    {
        if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
    }

    static string? Name(ReadOnlySpan<byte> pe, int at)
    {
        if (at < 0 || at >= pe.Length) return null;
        int end = at;
        while (end < pe.Length && end - at < 260 && pe[end] != 0) end++;
        if (end == at || end >= pe.Length || pe[end] != 0) return null;
        var s = Encoding.ASCII.GetString(pe[at..end]);
        foreach (char c in s) if (c < 0x20 || c > 0x7E || c is '\\' or '/' or ':') return null;
        return s;
    }

    static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(at, 2));
    static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at, 4));
    static ulong U64(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(at, 8));
}
