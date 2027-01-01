using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>
/// Finder's own tags, read from and written to the files themselves, so both show the same. Seven of them have a colour;
/// the user's other tags are kept whatever is changed here.
/// </summary>
public static class Tags
{
    const string Name = "com.apple.metadata:_kMDItemUserTags", Info = "com.apple.FinderInfo";
    /// <summary>The colours in the order Files shows them (as Finder does), with macOS' number for each.</summary>
    public static readonly (string Name, int Code, Color Color)[] Colours =
    [
        ("Red", 6, Color.FromRgb(0xFF, 0x45, 0x3A)), ("Orange", 7, Color.FromRgb(0xFF, 0x9F, 0x0A)), ("Yellow", 5, Color.FromRgb(0xFF, 0xD6, 0x0A)), ("Green", 2, Color.FromRgb(0x30, 0xD1, 0x58)),
        ("Blue", 4, Color.FromRgb(0x0A, 0x84, 0xFF)), ("Purple", 3, Color.FromRgb(0xBF, 0x5A, 0xF2)), ("Gray", 1, Color.FromRgb(0x8E, 0x8E, 0x93)),
    ];
    /// <summary>What each colour is called here: the name Finder gave the tag, when the user renamed it there.</summary>
    static string Called(int i) => FilesApp.Settings.Files.TagNames[i];

    static List<string> Read(string path)
    {
        var b = Disk.Attribute(path, Name); if (b is null || b.Length == 0) return [];
        return Mac.Pool(() => { var a = Native.Send4(Mac.C("NSPropertyListSerialization"), Mac.S("propertyListWithData:options:format:error:"), Mac.Data(b), 0, 0, 0); var l = new List<string>(); if (a == 0 || (byte)Mac.Send(a, Mac.S("isKindOfClass:"), Mac.C("NSArray")) == 0) return l; long n = Mac.Send(a, Mac.S("count")); for (nint i = 0; i < n; i++) { var s = Mac.Send(a, Mac.S("objectAtIndex:"), i); if ((byte)Mac.Send(s, Mac.S("isKindOfClass:"), Mac.C("NSString")) != 0) l.Add(Mac.Text(s)); } return l; });
    }
    static int Code(string tag) { int at = tag.LastIndexOf('\n'); return at >= 0 && int.TryParse(tag[(at + 1)..], out var c) ? c : 0; }
    /// <summary>The colours on a file, as bits in the order of <see cref="Colours"/>.</summary>
    public static int Of(string path) { int bits = 0; foreach (var t in Read(path)) { int c = Code(t); for (int i = 0; i < 7; i++) if (c == Colours[i].Code || c == 0 && string.Equals(t.Split('\n')[0], Called(i), StringComparison.OrdinalIgnoreCase)) bits |= 1 << i; } return bits; }

    /// <summary>The colours on a file, and the names of its other tags.</summary>
    public static (int Colours, IReadOnlyList<string> Others) All(string path)
    {
        var l = Read(path); if (l.Count == 0) return (0, []); int bits = 0; List<string>? more = null;
        foreach (var t in l) { int c = Code(t), hit = -1; var n = t.Split('\n')[0]; for (int i = 0; i < 7; i++) if (c == Colours[i].Code || c == 0 && string.Equals(n, Called(i), StringComparison.OrdinalIgnoreCase)) hit = i; if (hit >= 0) bits |= 1 << hit; if (hit < 0 || c != 0 && !string.Equals(n, Called(hit), StringComparison.OrdinalIgnoreCase) && !string.Equals(n, Colours[hit].Name, StringComparison.OrdinalIgnoreCase)) (more ??= []).Add(n); } return (bits, more ?? (IReadOnlyList<string>)[]);
    }
    /// <summary>Puts a tag of any name on a file or takes it off. One that Finder gave a colour keeps it.</summary>
    public static void SetNamed(string path, string name, bool on)
    {
        if (Guard.WhyFixed(path) is { } no && !AtHome(path)) throw new IOException(no); name = name.Trim(); if (name.Length == 0) return; var l = Read(path); bool Is(string t) => string.Equals(t.Split('\n')[0], name, StringComparison.OrdinalIgnoreCase); if (on) { if (l.Any(Is)) return; int c = Array.FindIndex(Colours, x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); for (int i = 0; i < 7 && c < 0; i++) if (string.Equals(Called(i), name, StringComparison.OrdinalIgnoreCase)) c = i; l.Add(name + "\n" + (c < 0 ? 0 : Colours[c].Code)); } else if (l.RemoveAll(Is) == 0) return; Write(path, l);
    }

    /// <summary>Turns one colour on or off for a file. Everything else about its tags stays.</summary>
    public static void Set(string path, int colour, bool on)
    {
        if (Guard.WhyFixed(path) is { } no && !AtHome(path)) throw new IOException(no); var l = Read(path); int code = Colours[colour].Code; l.RemoveAll(t => Code(t) == code || Code(t) == 0 && string.Equals(t.Split('\n')[0], Called(colour), StringComparison.OrdinalIgnoreCase)); if (on) l.Add(Called(colour) + "\n" + code); Write(path, l);
    }
    static bool AtHome(string path) => Disk.Parent(path) == Spots.Home && !Disk.Peek(path).Locked; // Documents, Downloads… may have a colour
    public static void Clear(string path) { if (Guard.WhyFixed(path) is { } no && !AtHome(path)) throw new IOException(no); Write(path, Read(path).Where(t => Code(t) == 0).ToList()); }
    static void Write(string path, List<string> tags)
    {
        byte[]? b = tags.Count == 0 ? null : Mac.Pool(() => { var a = Mac.Send(Mac.C("NSMutableArray"), Mac.S("array")); foreach (var t in tags) Mac.Send(a, Mac.S("addObject:"), Mac.Str(t)); return Mac.Bytes(Native.Send4(Mac.C("NSPropertyListSerialization"), Mac.S("dataWithPropertyList:format:options:error:"), a, 200, 0, 0)); });
        Disk.SetAttribute(path, Name, b);
        // The one colour older programs know: three bits in the Finder's information about the file.
        if (Disk.Look(path).Kind == Kind.Link) return; var f = Disk.Attribute(path, Info) is { Length: 32 } old ? old : new byte[32]; int last = tags.Select(Code).LastOrDefault(c => c is > 0 and < 8); f[9] = (byte)(f[9] & ~0x0E | last << 1); Disk.SetAttribute(path, Info, f.All(x => x == 0) ? null : f);
    }

    /// <summary>For the checks: instead of asking Spotlight.</summary>
    internal static Func<int, List<string>>? StandIn; internal static Func<string?, List<string>>? NamedStandIn;
    /// <summary>Everything on this Mac with a tag of this name.</summary>
    public static async Task<List<string>> Named(string name, CancellationToken stop) { if (NamedStandIn is not null) return NamedStandIn(name); var l = new List<string>(); await Spotlight.Ask($"kMDItemUserTags == \"{Spotlight.Quote(name)}\"cd", null, l.Add, stop); return l; }
    /// <summary>The names of all tags in use on this Mac that aren't one of the seven colours, the most used first.</summary>
    public static async Task<List<string>> InUse(CancellationToken stop)
    {
        List<string> l = []; if (NamedStandIn is not null) l = NamedStandIn(null); else await Spotlight.Ask("kMDItemUserTags == \"*\"", null, l.Add, stop);
        return await Task.Run(() => l.Take(20_000).SelectMany(p => All(p).Others).GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(60).ToList(), stop);
    }
    /// <summary>Everything on this Mac with a colour, as Spotlight knows it.</summary>
    public static async Task<List<string>> Everywhere(int colour, CancellationToken stop) { if (StandIn is not null) return StandIn(colour); var l = new List<string>(); await Spotlight.Ask($"kMDItemUserTags == \"{Spotlight.Quote(Called(colour))}\"cd", null, l.Add, stop); return l; }
}
