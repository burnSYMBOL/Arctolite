using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Controls.ApplicationLifetimes;

namespace Arctolite.UI;

/// <summary>
/// The app's icon in the menu bar, with a short text beside it if wanted ("72°", "4:59"). It costs nothing while nothing
/// changes: set a new text only when it differs, never on a fast timer. This is macOS' own item (NSStatusItem) and not
/// Avalonia's TrayIcon, which has one square place only: a text was cut off after two letters.
/// </summary>
public static unsafe partial class StatusItem
{
    static nint _item, _menu, _target; static string? _symbol;
    /// <summary>What it shows now (also in the checks, where no icon appears). Null: it isn't there.</summary>
    public static string? Text { get; private set; }
    public static IReadOnlyList<BarItem> Items { get; private set; } = [];
    public static bool Shown { get; private set; }

    /// <param name="symbol">An SF Symbol's name.</param><param name="items">Its menu; "-" is a line. "Quit" is added at the end.</param>
    public static void Set(string symbol, string? text, IReadOnlyList<BarItem> items)
    {
        bool sameMenu = _item != 0 && items.Select(i => (i.Text, i.Act is null)).SequenceEqual(Items.Select(i => (i.Text, i.Act is null))), sameText = _item != 0 && text == Text; Shown = true; Text = text; Items = items;
        if (MacApp.Headless || Mac.Quiet || Application.Current is null || sameMenu && sameText && symbol == _symbol) return;
        Mac.Pool(() =>
        {
            if (_item == 0)
            {
                _item = Send(Mac.SendD(Send(C("NSStatusBar"), S("systemStatusBar")), S("statusItemWithLength:"), -1), S("retain")); // (-1: as wide as it needs)
                _menu = Send(Send(C("NSMenu"), S("alloc")), S("init")); Send(_menu, S("setAutoenablesItems:"), 0); Send(_item, S("setMenu:"), _menu); _symbol = null; sameText = false;
                Send(Send(_item, S("button")), S("setFont:"), SendFont(C("NSFont"), S("monospacedDigitSystemFontOfSize:weight:"), 0, 0)); Send(Send(_item, S("button")), S("setToolTip:"), Mac.Str(MacApp.Info.Name));
            }
            var b = Send(_item, S("button"));
            if (symbol != _symbol) { _symbol = symbol; var pic = Send(C("NSImage"), S("imageWithSystemSymbolName:accessibilityDescription:"), Mac.Str(symbol), Mac.Str(MacApp.Info.Name)); if (pic != 0) Send(pic, S("setTemplate:"), 1); Send(b, S("setImage:"), pic); }
            if (!sameText) { Send(b, S("setTitle:"), Mac.Str(string.IsNullOrEmpty(text) ? "" : " " + text)); Send(b, S("setImagePosition:"), string.IsNullOrEmpty(text) ? 1 : 7); } // the picture alone, or before the words
            if (!sameMenu)
            {
                Send(_menu, S("removeAllItems")); for (int n = 0; n < items.Count; n++) Line(items[n].Text, n, items[n].Act is not null); Line("-", 0, false); Line("Quit " + MacApp.Info.Name, -1, true);
            }
            return 0;
        });
    }
    static void Line(string text, int tag, bool on)
    {
        if (text == "-") { Send(_menu, S("addItem:"), Send(C("NSMenuItem"), S("separatorItem"))); return; }
        var i = Send(Send(Send(C("NSMenuItem"), S("alloc")), S("initWithTitle:action:keyEquivalent:"), Mac.Str(text), S("arctolitePick:"), Mac.Str("")), S("autorelease")); Send(i, S("setTarget:"), Target()); Send(i, S("setTag:"), tag); Send(i, S("setEnabled:"), on ? 1 : 0); Send(_menu, S("addItem:"), i);
    }
    public static void Remove()
    {
        Shown = false; Text = null; Items = []; _symbol = null; if (_item == 0) return;
        Mac.Pool(() => { Send(Send(C("NSStatusBar"), S("systemStatusBar")), S("removeStatusItem:"), _item); Send(_item, S("release")); Send(_menu, S("release")); _item = _menu = 0; return 0; });
    }

    static nint C(string n) => Mac.C(n); static nint S(string n) => Mac.S(n); static nint Send(nint o, nint s) => Mac.Send(o, s); static nint Send(nint o, nint s, nint a) => Mac.Send(o, s, a); static nint Send(nint o, nint s, nint a, nint b) => Mac.Send(o, s, a, b); static nint Send(nint o, nint s, nint a, nint b, nint c) => Mac.Send(o, s, a, b, c);
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint SendFont(nint o, nint s, double size, double weight);
    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint super, string name, nint extra);
    [LibraryImport("/usr/lib/libobjc.A.dylib")] private static partial void objc_registerClassPair(nint c);
    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addMethod(nint c, nint sel, nint imp, string types);
    static nint Target()
    {
        if (_target != 0) return _target; var k = objc_allocateClassPair(C("NSObject"), "ArctoliteStatusTarget", 0); class_addMethod(k, S("arctolitePick:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnPick, "v@:@"); objc_registerClassPair(k);
        return _target = Send(Send(k, S("alloc")), S("init"));
    }
    /// <summary>A line was chosen. What it does runs once the menu is gone, so a window or a question can open from it.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnPick(nint self, nint sel, nint item)
    {
        int at = (int)Mac.Send(item, Mac.S("tag")); var act = at >= 0 && at < Items.Count ? Items[at].Act : null;
        Dispatcher.UIThread.Post(() => { try { if (at < 0) (Application.Current?.ApplicationLifetime as IControlledApplicationLifetime)?.Shutdown(); else act?.Invoke(); } catch (Exception e) { Log.Error("Menu bar", e); } });
    }
}

/// <summary>
/// Closing the main window doesn't quit the app while it has something to do (a timer set, alerts wanted): the window
/// goes, the Dock icon too, and the <see cref="StatusItem"/> stays, so nobody is left wondering what is running.
/// </summary>
public static class Linger
{
    static Window? _main; static bool _shown;
    /// <summary>The app is ending for good: the next time the window closes it really does (the checks' "restart").</summary>
    internal static bool Ending { get; set; }
    /// <param name="stays">Asked when the window is closed: whether there is still something to do.</param>
    /// <param name="status">Puts the status item there (call <see cref="StatusItem.Set"/>). An app without one can't be found again, so it's required.</param>
    /// <param name="hidden">Stop what only a visible window needs.</param>
    public static void Wire(Window main, Func<bool> stays, Action status, Action? hidden = null)
    {
        _main = main; _shown = main.IsVisible; main.Opened += (_, _) => { if (_main == main) _shown = true; };
        main.Closing += (_, e) =>
        {
            if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown || e.Cancel || Ending || !stays()) return;
            e.Cancel = true; Dispatcher.UIThread.Post(() => { if (main.WindowState == WindowState.FullScreen) main.WindowState = WindowState.Normal; status(); main.Hide(); hidden?.Invoke(); Front.InDock(false); });
        };
        main.Closed += (_, _) => { if (_main == main) { _main = null; StatusItem.Remove(); } };
        MacApp.Reopened += Show;
    }
    /// <summary>Whether the app runs without its window. Not while it starts: a window that hasn't come up yet isn't hidden (Clock once ended itself there).</summary>
    public static bool Hidden => _shown && _main is { IsVisible: false };
    /// <summary>Brings the window back.</summary>
    public static void Show() { if (_main is not { } w) return; Front.InDock(true); w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); }
    /// <summary>Nothing left to do: without a window the app ends.</summary>
    public static void Done() { if (Hidden && !MacApp.Headless) (Application.Current?.ApplicationLifetime as IControlledApplicationLifetime)?.Shutdown(); }
}
