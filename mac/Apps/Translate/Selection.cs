using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// The words selected in other apps. Two ways: macOS' Services menu, where the other app hands them over itself (nothing to
/// allow), and, only when the user switched it on, Accessibility: then the shortcut takes them itself and can put the
/// translation in their place.
/// </summary>
static partial class Selection
{
    const string AX = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", ObjC = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(AX)] private static partial byte AXIsProcessTrustedWithOptions(nint options);
    [LibraryImport(AX)] private static partial nint AXUIElementCreateApplication(int pid);
    [LibraryImport(AX)] private static partial int AXUIElementCopyAttributeValue(nint e, nint name, out nint value);
    [LibraryImport(AX)] private static partial int AXUIElementSetMessagingTimeout(nint e, float seconds);
    [LibraryImport(AX)] private static partial nint CGEventCreateKeyboardEvent(nint source, ushort key, byte down);
    [LibraryImport(AX)] private static partial void CGEventSetFlags(nint e, ulong flags);
    [LibraryImport(AX)] private static partial void CGEventPost(uint tap, nint e);
    [LibraryImport(AX)] private static partial ulong CGEventSourceFlagsState(int state);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static partial void CFRelease(nint o);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint super, string name, nint extra);
    [LibraryImport(ObjC)] private static partial void objc_registerClassPair(nint c);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addMethod(nint c, nint sel, nint imp, string types);

    // ── for the checks
    internal static bool StandInAllowed; internal static Func<string?>? StandIn; internal static Action<string>? PasteStandIn; internal static int TestAsked;

    /// <summary>macOS lets the app read and type in other apps. <paramref name="ask"/>: macOS shows its own question (once).</summary>
    public static bool Allowed(bool ask = false)
    {
        if (Mac.Quiet) { if (ask) TestAsked++; return StandInAllowed; }
        return Mac.Pool(() => AXIsProcessTrustedWithOptions(ask ? Mac.Send(Mac.C("NSDictionary"), Mac.S("dictionaryWithObject:forKey:"), Mac.Send(Mac.C("NSNumber"), Mac.S("numberWithBool:"), 1), Mac.Str("AXTrustedCheckOptionPrompt")) : 0) != 0);
    }

    static string? Ask(int app)
    {
        if (app <= 0 || app == Environment.ProcessId) return null; nint a = AXUIElementCreateApplication(app), f = 0, v = 0;
        try
        {
            AXUIElementSetMessagingTimeout(a, 0.4f); if (AXUIElementCopyAttributeValue(a, Mac.Str("AXFocusedUIElement"), out f) != 0 || f == 0) return null; AXUIElementSetMessagingTimeout(f, 0.4f);
            if (AXUIElementCopyAttributeValue(f, Mac.Str("AXSubrole"), out v) == 0 && v != 0) { bool secret = Mac.Text(v) == "AXSecureTextField"; CFRelease(v); v = 0; if (secret) return ""; }
            return AXUIElementCopyAttributeValue(f, Mac.Str("AXSelectedText"), out v) == 0 && v != 0 ? Mac.Text(v) : null;
        }
        finally { if (v != 0) CFRelease(v); if (f != 0) CFRelease(f); if (a != 0) CFRelease(a); }
    }

    /// <summary>What is selected in an app. Null: nothing, or it may not be read. Call from the UI thread.</summary>
    public static async Task<string?> Read(int app)
    {
        if (Mac.Quiet) return StandInAllowed ? StandIn?.Invoke() : null; if (!Allowed()) return null;
        var t = await Task.Run(() => Mac.Pool(() => Ask(app))); if (t is "") return null; if (t?.Trim().Length > 0) return t;
        // Many apps (browsers, Electron) don't tell: they are asked to copy, and the clipboard is put back as it was.
        await KeysUp(); var kept = Keep(); long had = Count(); Press(8 /* C */); for (int i = 0; i < 12 && Count() == had; i++) await Task.Delay(40); if (Count() == had) { Free(kept); return null; }
        var s = Mac.Pool(() => Mac.Text(Mac.Send(Board, Mac.S("stringForType:"), Mac.Str("public.utf8-plain-text")))); PutBack(kept); return s.Trim().Length > 0 ? s : null;
    }

    /// <summary>Types ⌘V in the app that is in front again, with this text on the clipboard for that moment.</summary>
    public static async Task Paste(int app, string text)
    {
        if (Mac.Quiet) { PasteStandIn?.Invoke(text); return; } Front.Back(app); for (int i = 0; i < 20 && Front.App() != app; i++) await Task.Delay(40); if (Front.App() != app) return; await KeysUp(); var kept = Keep(); Mac.Pool(() => { Mac.Send(Board, Mac.S("clearContents")); return Mac.Send(Board, Mac.S("setString:forType:"), Mac.Str(text), Mac.Str("public.utf8-plain-text")); }); long mine = Count(); Press(9 /* V */); await Task.Delay(900); if (Count() == mine) PutBack(kept); else Free(kept);
    }

    static nint Board => Mac.Send(Mac.C("NSPasteboard"), Mac.S("generalPasteboard")); static long Count() => Mac.Pool(() => Mac.Send(Board, Mac.S("changeCount")));
    /// <summary>A copy of everything on the clipboard (the caller gives it back or frees it).</summary>
    static nint Keep() => Mac.Pool(() => { var all = Mac.Send(Mac.Send(Mac.C("NSMutableArray"), Mac.S("alloc")), Mac.S("init")); foreach (var i in Mac.Each(Mac.Send(Board, Mac.S("pasteboardItems")))) { var n = Mac.Send(Mac.Send(Mac.Send(Mac.C("NSPasteboardItem"), Mac.S("alloc")), Mac.S("init")), Mac.S("autorelease")); foreach (var t in Mac.Each(Mac.Send(i, Mac.S("types")))) if (Mac.Send(i, Mac.S("dataForType:"), t) is var d and not 0) Mac.Send(n, Mac.S("setData:forType:"), d, t); Mac.Send(all, Mac.S("addObject:"), n); } return all; });
    static void PutBack(nint kept) { Mac.Pool(() => { Mac.Send(Board, Mac.S("clearContents")); return Mac.Send(kept, Mac.S("count")) > 0 ? Mac.Send(Board, Mac.S("writeObjects:"), kept) : 0; }); Free(kept); }
    static void Free(nint kept) => Mac.Send(kept, Mac.S("release"));
    /// <summary>The shortcut's own keys must be let go first, or ⌘C becomes ⌃⇧⌘C.</summary>
    static async Task KeysUp() { for (int i = 0; i < 25 && (CGEventSourceFlagsState(0) & 0x1E0000) != 0; i++) await Task.Delay(40); }
    static void Press(ushort key) { foreach (byte down in (ReadOnlySpan<byte>)[1, 0]) { var e = CGEventCreateKeyboardEvent(0, key, down); if (e == 0) return; CGEventSetFlags(e, 0x100000); CGEventPost(0, e); CFRelease(e); } }

    // ── the Services menu
    static nint _provider;
    /// <summary>Tells macOS who answers "Translate with Arctolite" (Info.plist, NSServices). Once the app is up.</summary>
    public static void Serve()
    {
        if (Mac.Quiet || _provider != 0) return; Mac.Pool(() => { Mac.Load("AppKit"); return Mac.Send(Mac.Send(Mac.C("NSApplication"), Mac.S("sharedApplication")), Mac.S("setServicesProvider:"), Provider()); });
    }
    static unsafe nint Provider()
    {
        if (_provider != 0) return _provider; var k = objc_allocateClassPair(Mac.C("NSObject"), "ArctoliteTranslateService", 0); class_addMethod(k, Mac.S("translateText:userData:error:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, void>)&OnService, "v@:@@^@"); objc_registerClassPair(k); return _provider = Mac.Send(Mac.Send(k, Mac.S("alloc")), Mac.S("init"));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnService(nint self, nint sel, nint board, nint data, nint error) { try { var t = Mac.Text(Mac.Send(board, Mac.S("stringForType:"), Mac.Str("public.utf8-plain-text"))); if (t.Trim().Length > 0) Dispatcher.UIThread.Post(() => QuickTranslate.Show(t)); } catch (Exception e) { Log.Warn("Service: " + e.GetType().Name); } }

    /// <summary>Without a window: hands the service a text on a clipboard of its own, as macOS would.</summary>
    internal static bool CheckService() => Mac.Pool(() =>
    {
        Mac.Load("AppKit"); var b = Mac.Send(Mac.C("NSPasteboard"), Mac.S("pasteboardWithUniqueName")); if (b == 0) return false; Mac.Send(b, Mac.S("clearContents")); Mac.Send(b, Mac.S("setString:forType:"), Mac.Str("hola"), Mac.Str("public.utf8-plain-text")); bool ok = Mac.Text(Mac.Send(b, Mac.S("stringForType:"), Mac.Str("public.utf8-plain-text"))) == "hola" && (byte)Mac.Send(Provider(), Mac.S("respondsToSelector:"), Mac.S("translateText:userData:error:")) != 0; if (MacApp.Headless) Mac.Send(Provider(), Mac.S("translateText:userData:error:"), b, 0, 0); Mac.Send(b, Mac.S("releaseGlobally")); return ok && NativeLibrary.TryGetExport(NativeLibrary.Load(AX), "AXUIElementCopyAttributeValue", out _);
    });
}

/// <summary>macOS' own dictionaries (those switched on in Dictionary): what a word means, without any network.</summary>
static partial class Lookup
{
    [StructLayout(LayoutKind.Sequential)] struct Range { public nint At, Length; }
    [LibraryImport("/System/Library/Frameworks/CoreServices.framework/CoreServices")] private static partial nint DCSCopyTextDefinition(nint dictionary, nint text, Range range);
    internal static Func<string, string?>? StandIn;
    /// <summary>One or two words, not a sentence.</summary>
    public static bool Fits(string s) { s = s.Trim(); return s.Length is > 0 and <= 40 && s.All(c => char.IsLetter(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark || c is '-' or '\'' or '’' or ' ') && s.Count(c => c == ' ') <= 1; }
    public static Task<string?> Find(string word) => Task.Run(() => StandIn is { } s ? s(word) : Real(word));
    internal static string? Real(string word) => Mac.Pool(() => { var w = Mac.Str(word.Trim()); var d = DCSCopyTextDefinition(0, w, new Range { At = 0, Length = word.Trim().Length }); if (d == 0) return null; var t = Mac.Text(d); Mac.Send(d, Mac.S("release")); return t.Length == 0 ? null : t; });
    /// <summary>Opens the word in Dictionary.</summary>
    public static void Open(string word) { if (Mac.Quiet) return; var i = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; i.ArgumentList.Add("dict://" + Uri.EscapeDataString(word.Trim())); System.Diagnostics.Process.Start(i)?.Dispose(); }
}
