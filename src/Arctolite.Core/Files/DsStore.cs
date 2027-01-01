using System.Buffers.Binary;
using System.Text;

namespace Arctolite.Core.Files;

/// <summary>
/// Reads the Mac's ".DS_Store" files: what Finder notes about the things in a folder. In the Trash that is where each one
/// came from ("ptbL": the folder, from the top of its drive) and what it was called there ("ptbN"). Only reads; anything
/// broken gives what could be read until then.
/// </summary>
public static class DsStore
{
    /// <summary>One note about one thing: <paramref name="Id"/> says what it is about, <paramref name="Text"/> is it, when it is words.</summary>
    public readonly record struct Note(string Name, string Id, string? Text);

    /// <summary>Where the things in a Trash came from, by their name there: the folder ("Users/me/Desktop/") and the name they had.</summary>
    public static Dictionary<string, (string Folder, string Name)> Origins(byte[] file)
    {
        var to = new Dictionary<string, (string Folder, string Name)>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in Read(file))
        {
            if (n.Text is null || n.Id is not ("ptbL" or "ptbN")) continue;
            var key = n.Name.Normalize(); var was = to.GetValueOrDefault(key);
            to[key] = n.Id == "ptbL" ? (n.Text, was.Name ?? "") : (was.Folder ?? "", n.Text);
        }
        foreach (var k in to.Keys.ToList()) if (to[k].Folder.Length == 0 && to[k].Name.Length > 0 == false) to.Remove(k);
        return to;
    }

    public static List<Note> Read(byte[] b)
    {
        var l = new List<Note>();
        try
        {
            if (b.Length < 36 || U(b, 0) != 1 || Encoding.ASCII.GetString(b, 4, 4) != "Bud1") return l;
            int root = (int)U(b, 8) + 4, count = (int)U(b, root); if (count is < 1 or > 1_000_000) return l;
            // The blocks' addresses, in whole pages of 256; then the names of the trees.
            uint Block(uint i) => i < count ? U(b, root + 8 + (int)i * 4) : throw new FormatException();
            int at = root + 8 + (count + 255) / 256 * 256 * 4; int trees = (int)U(b, at); at += 4; uint? first = null;
            for (int i = 0; i < trees && i < 64; i++) { int n = b[at++]; var name = Encoding.ASCII.GetString(b, at, n); at += n; if (name == "DSDB") first = U(b, at); at += 4; }
            if (first is not { } f) return l;
            var seen = new HashSet<uint>(); Node(U(b, Where(Block(f))), 0); return l;

            int Where(uint address) => (int)(address & ~0x1Fu) + 4;
            void Node(uint block, int deep)
            {
                if (deep > 32 || !seen.Add(block)) return; int p = Where(Block(block)); uint last = U(b, p); int n = (int)U(b, p + 4); p += 8;
                for (int i = 0; i < n; i++) { if (last != 0) { Node(U(b, p), deep + 1); p += 4; } p = Record(p); }
                if (last != 0) Node(last, deep + 1);
            }
            int Record(int p)
            {
                int n = (int)U(b, p) * 2; p += 4; var name = Encoding.BigEndianUnicode.GetString(b, p, n); p += n; var id = Encoding.ASCII.GetString(b, p, 4); var kind = Encoding.ASCII.GetString(b, p + 4, 4); p += 8; string? text = null;
                switch (kind)
                {
                    case "long": case "shor": case "type": p += 4; break;
                    case "bool": p += 1; break;
                    case "comp": case "dutc": p += 8; break;
                    case "blob": p += 4 + (int)U(b, p); break;
                    case "ustr": { int k = (int)U(b, p) * 2; text = Encoding.BigEndianUnicode.GetString(b, p + 4, k); p += 4 + k; break; }
                    default: throw new FormatException();
                }
                l.Add(new(name, id, text)); return p;
            }
        }
        catch (Exception e) when (e is FormatException or ArgumentException or IndexOutOfRangeException or OverflowException) { return l; }
    }
    static uint U(byte[] b, int at) => at >= 0 && at + 4 <= b.Length ? BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at)) : throw new FormatException();
}
