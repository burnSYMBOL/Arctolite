using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>macOS' own spell checker (NSSpellChecker), the one behind every Mac text field, in the languages it recognises by itself. On the window's thread only.</summary>
static partial class MacSpelling
{
    [StructLayout(LayoutKind.Sequential)] struct NSRange { public nint At, Length; }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial NSRange Check(nint o, nint s, nint text, nint from);
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint Guess(nint o, nint s, NSRange word, nint text, nint language, nint tag);
    static nint _checker; static bool _tried;
    static nint Checker { get { if (!_tried) { _tried = true; try { Mac.Load("AppKit"); var c = Mac.C("NSSpellChecker"); if (c != 0) _checker = Mac.Send(c, Mac.S("sharedSpellChecker")); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Spelling: " + e.Message); } } return _checker; } }
    public static bool Available => Checker != 0;
    static readonly HashSet<string> Ignored = new(StringComparer.CurrentCulture);
    /// <summary>For the checks: learned words go here, never into the user's own dictionary.</summary>
    public static HashSet<string>? LearnedStandIn { get; set; }

    /// <summary>The misspelt words of a line: where they start and how long they are.</summary>
    public static List<(int Start, int Length)> Check(string text)
    {
        var list = new List<(int, int)>(); if (!Available || !text.AsSpan().ContainsAnyExcept(' ', '\t')) return list;
        return Mac.Pool(() =>
        {
            var s = Mac.Str(text);
            for (nint from = 0; from < text.Length && list.Count < 200;)
            {
                var r = Check(Checker, Mac.S("checkSpellingOfString:startingAt:"), s, from); if (r.Length <= 0 || r.At < from || r.At + r.Length > text.Length) break; from = r.At + r.Length; var word = text.Substring((int)r.At, (int)r.Length);
                if (!Ignored.Contains(word) && LearnedStandIn?.Contains(word) != true && SpellingRules.ShouldFlag(text, (int)r.At, (int)r.Length)) list.Add(((int)r.At, (int)r.Length));
            }
            return list;
        });
    }
    public static List<string> Suggest(string word, int max = 6) => !Available ? [] : Mac.Pool(() =>
    {
        var g = Guess(Checker, Mac.S("guessesForWordRange:inString:language:inSpellDocumentWithTag:"), new NSRange { Length = word.Length }, Mac.Str(word), 0, 0); return g == 0 ? new List<string>() : Mac.Each(g).Take(max).Select(Mac.Text).Where(t => t.Length > 0).ToList();
    });
    /// <summary>Adds the word to the Mac's dictionary: every app knows it then.</summary>
    public static void Learn(string word) { if (LearnedStandIn is { } l) l.Add(word); else if (Available && !Mac.Quiet) Mac.Pool(() => Mac.Send(Checker, Mac.S("learnWord:"), Mac.Str(word))); }
    /// <summary>Stops flagging the word until Notes quits.</summary>
    public static void Ignore(string word) => Ignored.Add(word);
}

/// <summary>
/// Red wavy lines under misspelt words, only for what's on screen. Lines are checked a moment after typing or scrolling
/// stops, a few milliseconds at a time, and remembered by their text; drawing never waits for it.
/// </summary>
sealed class SpellingUnderliner : IBackgroundRenderer
{
    readonly TextView _view; readonly Func<int> _caret; readonly Dictionary<string, List<(int Start, int Length)>> _known = new(); readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(160) };
    readonly IPen _pen = new Pen(new SolidColorBrush(Color.FromRgb(0xE8, 0x3B, 0x3B)), 1.2, lineJoin: PenLineJoin.Round).ToImmutable(); bool _on; const int Longest = 4000;

    public SpellingUnderliner(TextView view, Func<int> caret) { _view = view; _caret = caret; _soon.Tick += (_, _) => Work(); view.VisualLinesChanged += (_, _) => { if (_on) { _soon.Stop(); _soon.Start(); } }; }
    public KnownLayer Layer => KnownLayer.Selection;
    public bool Enabled { get => _on; set { _on = value && MacSpelling.Available; if (!_on) { _known.Clear(); _soon.Stop(); } else _soon.Start(); } }
    /// <summary>Forgets what was found (a word was learned or ignored).</summary>
    public void Clear() { _known.Clear(); if (_on) _soon.Start(); _view.InvalidateLayer(Layer); }

    IEnumerable<DocumentLine> Lines()
    {
        if (_view.Document is null || !_view.VisualLinesValid) yield break;
        foreach (var vl in _view.VisualLines) for (var l = vl.FirstDocumentLine; l is not null && l.LineNumber <= vl.LastDocumentLine.LineNumber; l = l.NextLine) if (l.Length is > 0 and <= Longest) yield return l;
    }
    void Work()
    {
        _soon.Stop(); if (!_on || _view.Document is not { } d) return; var t = System.Diagnostics.Stopwatch.StartNew(); bool more = false, found = false; if (_known.Count > 4000) _known.Clear();
        foreach (var l in Lines().ToList()) { var text = d.GetText(l); if (_known.ContainsKey(text)) continue; if (t.ElapsedMilliseconds > 8) { more = true; break; } _known[text] = MacSpelling.Check(text); found = true; }
        if (found) _view.InvalidateLayer(Layer); if (more) _soon.Start();
    }

    /// <summary>The misspelt word at an offset, or null.</summary>
    public (int Start, int Length)? ErrorAt(TextDocument doc, int offset)
    {
        if (!_on || offset < 0 || offset > doc.TextLength) return null; var l = doc.GetLineByOffset(offset); if (l.Length is 0 or > Longest) return null; var text = doc.GetText(l); if (!_known.TryGetValue(text, out var e)) e = _known[text] = MacSpelling.Check(text);
        foreach (var (s, n) in e) if (offset >= l.Offset + s && offset <= l.Offset + s + n) return (l.Offset + s, n); return null;
    }
    public void Draw(TextView view, DrawingContext dc)
    {
        if (!_on || view.Document is not { } d) return; int caret = _caret();
        foreach (var l in Lines()) if (_known.TryGetValue(d.GetText(l), out var e)) foreach (var (s, n) in e)
                {
                    if (caret == l.Offset + s + n) continue; // still being typed
                    foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = l.Offset + s, Length = n })) Wave(dc, r);
                }
    }
    void Wave(DrawingContext dc, Rect r)
    {
        if (r.Width < 2) return; double y = r.Bottom - 1.5, x = r.X; bool up = true; var g = new StreamGeometry();
        using (var c = g.Open()) { c.BeginFigure(new Point(x, y), false); for (x += 2.5; x <= r.Right; x += 2.5, up = !up) c.LineTo(new Point(x, up ? y - 1.6 : y)); c.EndFigure(false); } dc.DrawGeometry(null, _pen, g);
    }
}
