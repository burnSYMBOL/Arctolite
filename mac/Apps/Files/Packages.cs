using System.Collections.Concurrent;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>Folders that Finder shows as one file: apps, photo libraries, Pages documents… macOS knows them by their extension.</summary>
public static class Packages
{
    static readonly ConcurrentDictionary<string, bool> Known = new(StringComparer.OrdinalIgnoreCase);
    static readonly string[] Always = [".app", ".bundle", ".framework", ".plugin", ".kext", ".photoslibrary", ".musiclibrary", ".tvlibrary", ".imovielibrary", ".fcpbundle", ".band", ".logicx", ".rtfd", ".pages", ".numbers", ".key", ".xcodeproj", ".xcworkspace", ".playground", ".sparsebundle", ".pkg", ".mpkg", ".prefpane", ".qlgenerator", ".saver", ".scptd", ".workflow", ".wdgt", ".download", ".xcarchive", ".dsym", ".mdimporter", ".component", ".vst", ".vst3", ".aplibrary", ".photolibrary", ".migratedphotolibrary", ".lpdf", ".oo3", ".graffle", ".ulysses", ".bear", ".textbundle", ".lbdb", ".theater", ".colorsync", ".driver", ".systemextension", ".appex", ".xpc"];
    /// <summary>A folder of this name is a package.</summary>
    public static bool Is(string name)
    {
        var ext = Path.GetExtension(name); if (ext.Length < 2) return false; if (ext.Equals(".framework", StringComparison.OrdinalIgnoreCase)) return false; // Finder opens frameworks
        return Known.GetOrAdd(ext, e => Always.Contains(e, StringComparer.OrdinalIgnoreCase) || Mac.Pool(() => { Mac.Load("UniformTypeIdentifiers"); var c = Mac.C("UTType"); if (c == 0) return false; var t = Mac.Send(c, Mac.S("typeWithFilenameExtension:conformingToType:"), Mac.Str(e[1..].ToLowerInvariant()), Mac.Send(c, Mac.S("typeWithIdentifier:"), Mac.Str("com.apple.package"))); return t != 0 && (byte)Mac.Send(t, Mac.S("isDeclared")) != 0; }));
    }
    /// <summary>The path is somewhere inside a package that is itself below <paramref name="root"/>.</summary>
    public static bool Within(string path, string root) { for (var p = Path.GetDirectoryName(path); p is not null && p.Length > root.TrimEnd('/').Length; p = Path.GetDirectoryName(p)) if (Is(Disk.Name(p))) return true; return false; }
}
