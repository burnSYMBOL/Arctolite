using System.Security.Cryptography;
using Arctolite.Core.Apps.Bible;
using Arctolite.UI.Apps.Bible;

namespace Arctolite.Checks;

/// <summary>
/// Makes what's inside the app from the two downloaded files:
/// <code>Shots pack eng-web.usfx.xml cross_references.txt Apps/Bible/Data</code>
/// The Bible: seven1m/open-bibles at the commit in BibleCatalog (public domain). The cross-references:
/// https://a.openbible.info/data/cross-references.zip (OpenBible.info, CC BY 4.0).
/// </summary>
static class Pack
{
    public static int Run(string web, string related, string to)
    {
        if (!Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(web))).Equals(BuiltIn.Translation.Sha256)) { Console.WriteLine("That isn't the file the catalog names."); return 1; }
        using var f = File.OpenRead(web); var verses = BibleImport.Read(f, BibleFormat.Usfx, notes: true).ToList(); var a = BuiltIn.Pack(verses); var b = CrossReferences.Pack(File.ReadLines(related)); Directory.CreateDirectory(to); File.WriteAllBytes(Path.Combine(to, "web.br"), a); File.WriteAllBytes(Path.Combine(to, "related.br"), b);
        Console.WriteLine($"{verses.Count} verses, {verses.Sum(v => v.Notes?.Count ?? 0)} footnotes: {a.Length:N0} bytes; related passages: {b.Length:N0} bytes"); return 0;
    }
}
