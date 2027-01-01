using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite;

public enum PdfFieldKind { Text, Check, Radio, Choice }
/// <summary>A place to fill in on a PDF's page. <see cref="Box"/>: fractions of the page as it's looked at. A check box and a round button are "1" or "0"; <see cref="Typed"/>: other words than the listed ones are fine too.</summary>
public sealed record PdfField(int Page, int Index, string Name, PdfFieldKind Kind, Rect Box, string Value, string[] Options, bool Lines, int Most, bool Secret, bool Typed) { public string Key => $"{Page}:{Index}"; }

/// <summary>
/// Filling in forms. What's typed is laid over the document in memory (so it's drawn, printed and saved in a copy); the
/// file itself is never written. The app keeps the values and hands them back with <see cref="Fill"/> when it's opened again.
/// </summary>
public sealed unsafe partial class Pdf
{
    readonly Dictionary<(int Page, int Index), string> _filled = new();

    static List<nint> Marks(nint page) => Mac.Each(Mac.Send(page, Mac.S("annotations"))).ToList();
    static bool Says(nint o, string what) => (byte)Mac.Send(o, Mac.S(what)) != 0;
    static PdfFieldKind? KindOf(nint a)
    {
        if (Mac.Text(Mac.Send(a, Mac.S("type"))) != "Widget") return null; var t = Mac.Text(Mac.Send(a, Mac.S("widgetFieldType"))).TrimStart('/');
        return t switch { "Tx" => PdfFieldKind.Text, "Ch" => PdfFieldKind.Choice, "Btn" => Mac.Send(a, Mac.S("widgetControlType")) switch { 1 => PdfFieldKind.Radio, 2 => PdfFieldKind.Check, _ => null }, _ => null };
    }
    static string ValueOf(nint a, PdfFieldKind kind) => kind is PdfFieldKind.Check or PdfFieldKind.Radio ? Mac.Send(a, Mac.S("buttonWidgetState")) == 1 ? "1" : "0" : Mac.Text(Mac.Send(a, Mac.S("widgetStringValue"))).Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>What can be filled in on a page, in the order macOS lists it. Locked fields, plain buttons and signatures aren't among them.</summary>
    public List<PdfField> FieldsOf(int index) => ReadPage(index, new List<PdfField>(), (_, p) =>
    {
        var list = new List<PdfField>(); var (box, turn) = Shape(p); if (!Fine(box)) return list; var all = Marks(p);
        for (int i = 0; i < all.Count && list.Count < 1000; i++)
        {
            var a = all[i]; if (KindOf(a) is not { } kind || Says(a, "isReadOnly") || SendGetRect(a, Mac.S("bounds")) is var r && !Fine(r)) continue;
            var options = kind == PdfFieldKind.Choice && Mac.Send(a, Mac.S("choices")) is var c && c != 0 ? Mac.Each(c).Select(o => Is(o, "NSString") ? Mac.Text(o) : "").Where(o => o.Length > 0).ToArray() : [];
            list.Add(new PdfField(index, i, Mac.Text(Mac.Send(a, Mac.S("fieldName"))), kind, Seen(SendGetRect(a, Mac.S("bounds")), box, turn), ValueOf(a, kind), options, kind == PdfFieldKind.Text && Says(a, "isMultiline"), (int)Math.Clamp(kind == PdfFieldKind.Text ? Mac.Send(a, Mac.S("maximumLength")) : 0, 0, 100_000), kind == PdfFieldKind.Text && Says(a, "isPasswordField"), kind == PdfFieldKind.Choice && !Says(a, "isListChoice")));
        }
        return list;
    });

    /// <summary>Fills one in. The pages that look different now (one name can stand on several); empty when it couldn't be.</summary>
    public List<int> Fill(int page, int index, string value) => Read(new List<int>(), k => { var changed = Put(k, page, index, value); if (changed.Count > 0) _filled[(page, index)] = value; return changed; });
    List<int> Put(nint kit, int page, int index, string value)
    {
        var changed = new List<int>(); if (page < 0 || page >= Mac.Send(kit, Mac.S("pageCount"))) return changed; var p = Mac.Send(kit, Mac.S("pageAtIndex:"), page); var all = p == 0 ? [] : Marks(p); if (index < 0 || index >= all.Count) return changed; var a = all[index]; if (KindOf(a) is not { } kind || Says(a, "isReadOnly")) return changed; var name = Mac.Text(Mac.Send(a, Mac.S("fieldName")));
        if (kind is PdfFieldKind.Check or PdfFieldKind.Radio)
        {
            // Of round buttons with one name only one is on.
            if (kind == PdfFieldKind.Radio && value == "1") foreach (int q in Near(kit, page)) foreach (var o in Marks(Mac.Send(kit, Mac.S("pageAtIndex:"), q))) if (o != a && KindOf(o) == PdfFieldKind.Radio && Mac.Text(Mac.Send(o, Mac.S("fieldName"))) == name && Mac.Send(o, Mac.S("buttonWidgetState")) != 0) { Mac.Send(o, Mac.S("setButtonWidgetState:"), 0); if (!changed.Contains(q)) changed.Add(q); }
            Mac.Send(a, Mac.S("setButtonWidgetState:"), value == "1" ? 1 : 0); if (!changed.Contains(page)) changed.Add(page); return changed;
        }
        foreach (int q in Near(kit, page)) foreach (var o in Marks(Mac.Send(kit, Mac.S("pageAtIndex:"), q))) if (o == a || name.Length > 0 && KindOf(o) == kind && Mac.Text(Mac.Send(o, Mac.S("fieldName"))) == name) { Mac.Send(o, Mac.S("setWidgetStringValue:"), Mac.Str(value)); if (!changed.Contains(q)) changed.Add(q); }
        return changed;
    }
    /// <summary>The pages where the same name may stand again: all of a short document, those around in a long one.</summary>
    static IEnumerable<int> Near(nint kit, int page) { int n = (int)Mac.Send(kit, Mac.S("pageCount")); int from = n <= 40 ? 0 : Math.Max(0, page - 5), to = n <= 40 ? n - 1 : Math.Min(n - 1, page + 5); return Enumerable.Range(from, to - from + 1).OrderBy(i => i != page); }
    /// <summary>Another copy of the document gets what was filled in too (for printing and saving).</summary>
    nint Filled(nint kit) { if (kit != 0) foreach (var ((page, index), v) in _filled) Put(kit, page, index, v); return kit; }

    /// <summary>Whether there's anything to fill in on the first pages.</summary>
    public bool HasForm(int pages = 30) { for (int i = 0; i < Math.Min(pages, Count); i++) if (FieldsOf(i).Count > 0) return true; return false; }

    /// <summary>Writes the document with what was filled in as a new file. False when macOS couldn't.</summary>
    public bool SaveCopy(string to)
    {
        if (string.Equals(Path.GetFullPath(to), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase)) return false;
        return Read(false, _ => { var d = Filled(OpenKit()); if (d == 0) return false; try { return (byte)Mac.Send(d, Mac.S("writeToFile:"), Mac.Str(Path.GetFullPath(to))) != 0 && new FileInfo(to) is { Exists: true, Length: > 0 }; } finally { Mac.Send(d, Mac.S("release")); } });
    }
}
