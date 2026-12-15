using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Windows' own spell checker (the Spelling API behind every Windows text box, Windows 8 and later), in the language
/// of the keyboard you're typing with (else the Windows display language, else English). AvalonEdit isn't a WPF
/// TextBox, so WPF's SpellCheck can't be used on it; this is the same engine underneath. UI thread only.
/// </summary>
static class WindowsSpelling
{
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages { get; }
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpellChecker
    {
        string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
        void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
        void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumSpellingError
    {
        [PreserveSig] int Next(out ISpellingError? value);
    }

    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpellingError
    {
        uint StartIndex { get; }
        uint Length { get; }
        int CorrectiveAction { get; }
        string Replacement { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
    }

    static readonly Guid FactoryClsid = new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");
    static ISpellCheckerFactory? _factory;
    static bool _factoryFailed;
    static ISpellChecker? _checker;
    static string? _tag;

    /// <summary>Raised when the language changes (the cached results are stale).</summary>
    public static event Action? LanguageChanged;

    static ISpellCheckerFactory? Factory
    {
        get
        {
            if (_factory is not null || _factoryFailed) return _factory;
            try { _factory = (ISpellCheckerFactory?)Activator.CreateInstance(Type.GetTypeFromCLSID(FactoryClsid, throwOnError: true)!); }
            catch (Exception ex) { _factoryFailed = true; Log.Error("Notes spelling", ex); }
            return _factory;
        }
    }

    static string? _wanted;
    static bool _watching;

    /// <summary>The language to check: the keyboard's, else Windows', else English (US). Worked out again when you switch keyboards.</summary>
    static string WantedTag()
    {
        if (_wanted is not null) return _wanted;
        if (!_watching)
        {
            _watching = true;
            try { InputLanguageManager.Current.InputLanguageChanged += (_, _) => { _wanted = null; LanguageChanged?.Invoke(); }; } catch { }
        }
        return _wanted = FindTag();
    }

    static string FindTag()
    {
        var f = Factory;
        if (f is null) return "en-US";
        var candidates = new List<string>();
        try { if (InputLanguageManager.Current?.CurrentInputLanguage is { } kb) candidates.Add(kb.IetfLanguageTag); } catch { }
        candidates.Add(CultureInfo.CurrentUICulture.IetfLanguageTag);
        candidates.Add(CultureInfo.CurrentCulture.IetfLanguageTag);
        foreach (var c in candidates.ToList()) if (c.Contains('-')) candidates.Add(c[..c.IndexOf('-')]);
        candidates.Add("en-US");
        foreach (var c in candidates)
        {
            try { if (c.Length > 0 && f.IsSupported(c)) return c; } catch { }
        }
        return "en-US";
    }

    static ISpellChecker? Checker
    {
        get
        {
            if (Factory is not { } f) return null;
            var tag = WantedTag();
            if (_checker is not null && tag == _tag) return _checker;
            try
            {
                _checker = f.CreateSpellChecker(tag);
                _tag = tag;
            }
            catch (Exception ex) { Log.Error("Notes spelling", ex); _checker = null; }
            return _checker;
        }
    }

    /// <summary>True when Windows has a spell checker here.</summary>
    public static bool Available => Factory is not null;

    /// <summary>The misspelt words in a line: (start, length) pairs.</summary>
    public static List<(int Start, int Length)> Check(string text)
    {
        var list = new List<(int, int)>();
        if (text.Length == 0 || Checker is not { } c) return list;
        try
        {
            var errors = c.Check(text);
            while (errors.Next(out var e) == 0 && e is not null)
            {
                int s = (int)e.StartIndex, n = (int)e.Length;
                if (SpellingRules.ShouldFlag(text, s, n)) list.Add((s, n));
                Marshal.ReleaseComObject(e);
            }
            Marshal.ReleaseComObject(errors);
        }
        catch (Exception ex) { Log.Error("Notes spelling", ex); }
        return list;
    }

    /// <summary>Up to <paramref name="max"/> suggestions for a word.</summary>
    public static List<string> Suggest(string word, int max = 6)
    {
        var list = new List<string>();
        if (Checker is not { } c) return list;
        try
        {
            var e = c.Suggest(word);
            var one = new string[1];
            while (list.Count < max && e.Next(1, one, IntPtr.Zero) == 0) if (!string.IsNullOrEmpty(one[0])) list.Add(one[0]);
            Marshal.ReleaseComObject(e);
        }
        catch (Exception ex) { Log.Error("Notes spelling", ex); }
        return list;
    }

    /// <summary>Adds the word to the Windows dictionary (every app that uses Windows' spell checker learns it).</summary>
    public static void Learn(string word) { try { Checker?.Add(word); } catch (Exception ex) { Log.Error("Notes spelling", ex); } }

    /// <summary>Stops flagging the word until Notes closes.</summary>
    public static void Ignore(string word) { try { Checker?.Ignore(word); } catch (Exception ex) { Log.Error("Notes spelling", ex); } }
}

/// <summary>
/// Red squiggly underlines under misspelt words in the visible lines (only what's on screen is checked, and each line's
/// result is remembered by its text, so typing stays fast in big files).
/// </summary>
sealed class SpellingUnderliner : IBackgroundRenderer
{
    readonly Dictionary<string, List<(int Start, int Length)>> _cache = new();
    readonly Pen _pen;
    bool _enabled;

    public SpellingUnderliner()
    {
        _pen = new Pen(new SolidColorBrush(Color.FromRgb(0xE8, 0x3B, 0x3B)), 1.2) { LineJoin = PenLineJoin.Round };
        _pen.Freeze();
        // (A language change clears this through the window's RedrawSpelling, which unsubscribes when it closes; a
        // subscription here would keep every closed window's underliner and its cache alive in the static event.)
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value && WindowsSpelling.Available; if (!_enabled) _cache.Clear(); }
    }

    /// <summary>Forgets the results (after Add to dictionary / Ignore, or a language change).</summary>
    public void Clear() => _cache.Clear();

    List<(int Start, int Length)> Errors(string text)
    {
        if (_cache.TryGetValue(text, out var hit)) return hit;
        if (_cache.Count > 5000) _cache.Clear();
        return _cache[text] = WindowsSpelling.Check(text);
    }

    /// <summary>The misspelt word at a document offset (its start and length), or null.</summary>
    public (int Start, int Length)? ErrorAt(TextDocument doc, int offset)
    {
        if (!_enabled || offset < 0 || offset > doc.TextLength) return null;
        var line = doc.GetLineByOffset(offset);
        if (line.Length == 0 || line.Length > 4000) return null; // as Draw: very long lines aren't checked
        var text = doc.GetText(line.Offset, line.Length);
        foreach (var (s, n) in Errors(text))
            if (offset >= line.Offset + s && offset <= line.Offset + s + n) return (line.Offset + s, n);
        return null;
    }

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (!_enabled || textView.Document is not { } doc || !textView.VisualLinesValid) return;
        var seen = new HashSet<int>();
        foreach (var vl in textView.VisualLines)
        {
            for (var line = vl.FirstDocumentLine; line is not null && line.LineNumber <= vl.LastDocumentLine.LineNumber; line = line.NextLine)
            {
                if (!seen.Add(line.LineNumber) || line.Length == 0 || line.Length > 4000) continue;
                var text = doc.GetText(line.Offset, line.Length);
                foreach (var (s, n) in Errors(text))
                {
                    var seg = new TextSegment { StartOffset = line.Offset + s, Length = n };
                    foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, seg)) Squiggle(dc, r);
                }
            }
        }
    }

    void Squiggle(DrawingContext dc, Rect r)
    {
        if (r.Width < 2) return;
        double y = r.Bottom - 1.5, x = r.Left, step = 2.5;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(x, y), false, false);
            bool up = true;
            for (x += step; x <= r.Right; x += step, up = !up) ctx.LineTo(new Point(x, up ? y - 1.6 : y), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, _pen, g);
    }
}
