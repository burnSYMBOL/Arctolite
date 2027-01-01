using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>A key and the ones held with it, as Carbon counts them.</summary>
public readonly record struct KeyCombo(int Code, int Mods);

/// <summary>
/// The shortcut that works in every app. macOS itself watches for it (RegisterEventHotKey), so it needs no Accessibility
/// permission, sees no other key and costs nothing while it waits.
/// </summary>
public static unsafe partial class QuickKeys
{
    const int Cmd = 0x100, Shift = 0x200, Option = 0x800, Control = 0x1000;
    /// <summary>⌃⇧Space: ⌘Space is Spotlight's, ⌥Space ChatGPT's and Claude's, ⌃Space and ⌃⌥Space switch keyboards, and ⌃⌥A is one of Deskhand's.</summary>
    public static readonly KeyCombo Usual = new(0x31, Control | Shift);

    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    [LibraryImport(Carbon)] private static partial int RegisterEventHotKey(uint code, uint mods, ulong id, nint target, uint options, out nint made);
    [LibraryImport(Carbon)] private static partial int UnregisterEventHotKey(nint key);
    [LibraryImport(Carbon)] private static partial nint GetEventDispatcherTarget();
    [LibraryImport(Carbon)] private static partial int InstallEventHandler(nint target, delegate* unmanaged[Cdecl]<nint, nint, nint, int> handler, nuint count, uint* types, nint user, nint* made);
    [LibraryImport(Carbon)] private static partial int CopySymbolicHotKeys(nint* list);

    /// <summary>The checks' own keyboard: gets the keys and what they do, says whether they were free.</summary>
    public static Func<KeyCombo, Action, bool>? StandIn { get; set; }

    static nint _key; static bool _listens; static Action? _act;
    public static bool Held => _act is not null;

    /// <summary>Takes these keys (giving back the ones before). False: another app or macOS has them.</summary>
    public static bool Take(KeyCombo k, Action act)
    {
        Release(); _act = act;
        if (StandIn is { } s) return s(k, act);
        if (Mac.Quiet) return true;
        if (!_listens)
        {
            _listens = true; var kind = stackalloc uint[2] { 0x6B657962 /* keyb */, 5 /* a hot key was pressed */ };
            InstallEventHandler(GetEventDispatcherTarget(), &Pressed, 1, kind, 0, null);
        }
        var r = RegisterEventHotKey((uint)k.Code, (uint)k.Mods, 0x4152_4354UL | 1UL << 32, GetEventDispatcherTarget(), 0, out var key);
        if (r != 0) { Log.Warn("Shortcut: " + r); return false; }
        _key = key; return true;
    }
    public static void Release() { _act = null; if (_key != 0) { UnregisterEventHotKey(_key); _key = 0; } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Pressed(nint next, nint e, nint user) { Dispatcher.UIThread.Post(() => _act?.Invoke()); return 0; }

    /// <summary>Why these keys can't be used, in words. Null when they're fine.</summary>
    public static string? Problem(KeyCombo k, string name)
    {
        bool function = Function.ContainsValue(k.Code);
        if (!function && (k.Mods & (Control | Option | Cmd)) == 0) return $"{Label(k, name)} alone would get in the way of typing. Hold ⌃, ⌥ or ⌘ too.";
        if (!function && k.Mods is Cmd or (Cmd | Shift)) return $"Other apps use {Label(k, name)} themselves. Hold ⌃ or ⌥ too.";
        return TakenByMac().Contains(k) ? $"macOS uses {Label(k, name)} itself. You can change that in System Settings › Keyboard › Keyboard Shortcuts." : null;
    }

    /// <summary>The shortcuts macOS has switched on for itself (Spotlight, screenshots…).</summary>
    static HashSet<KeyCombo> TakenByMac() => Mac.Quiet ? [] : Mac.Pool(() =>
    {
        var all = new HashSet<KeyCombo>(); nint list = 0; if (CopySymbolicHotKeys(&list) != 0) return all;
        long N(nint d, string key) { var v = Mac.Send(d, Mac.S("objectForKey:"), Mac.Str(key)); return v == 0 ? 0 : Mac.Send(v, Mac.S("longLongValue")); }
        foreach (var d in Mac.Each(list)) if (N(d, "kHISymbolicHotKeyEnabled") != 0) all.Add(new((int)N(d, "kHISymbolicHotKeyCode"), (int)N(d, "kHISymbolicHotKeyModifiers") & (Cmd | Shift | Option | Control)));
        Mac.Send(list, Mac.S("release")); return all;
    });

    /// <summary>"⌃⇧Space".</summary>
    public static string Label(KeyCombo k, string name) => ((k.Mods & Control) != 0 ? "⌃" : "") + ((k.Mods & Option) != 0 ? "⌥" : "") + ((k.Mods & Shift) != 0 ? "⇧" : "") + ((k.Mods & Cmd) != 0 ? "⌘" : "") + (k.Code == 0x31 ? "Space" : name.Length > 0 ? name : "?");

    /// <summary>Pressed keys as a combination, and the key's name. Null for a modifier alone or a key without a code here.</summary>
    public static (KeyCombo Keys, string Name)? From(KeyEventArgs e)
    {
        int mods = (e.KeyModifiers.HasFlag(KeyModifiers.Control) ? Control : 0) | (e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? Option : 0) | (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Shift : 0) | (e.KeyModifiers.HasFlag(KeyModifiers.Meta) ? Cmd : 0);
        var p = e.PhysicalKey; if (Function.TryGetValue(p, out var f)) return (new(f, mods), p.ToString());
        if (Named.TryGetValue(p, out var n)) return (new(n.Code, mods), n.Name);
        if (!Codes.TryGetValue(p, out var code)) return null;
        // The letter as this keyboard has it (Avalonia's Key follows the layout), not where it sits on an American one.
        var name = e.Key is >= Key.A and <= Key.Z ? e.Key.ToString() : p.ToString().Replace("Digit", ""); return (new(code, mods), name);
    }
    static readonly Dictionary<PhysicalKey, int> Codes = new()
    {
        [PhysicalKey.A] = 0, [PhysicalKey.S] = 1, [PhysicalKey.D] = 2, [PhysicalKey.F] = 3, [PhysicalKey.H] = 4, [PhysicalKey.G] = 5, [PhysicalKey.Z] = 6, [PhysicalKey.X] = 7, [PhysicalKey.C] = 8, [PhysicalKey.V] = 9, [PhysicalKey.B] = 11,
        [PhysicalKey.Q] = 12, [PhysicalKey.W] = 13, [PhysicalKey.E] = 14, [PhysicalKey.R] = 15, [PhysicalKey.Y] = 16, [PhysicalKey.T] = 17, [PhysicalKey.Digit1] = 18, [PhysicalKey.Digit2] = 19, [PhysicalKey.Digit3] = 20, [PhysicalKey.Digit4] = 21,
        [PhysicalKey.Digit6] = 22, [PhysicalKey.Digit5] = 23, [PhysicalKey.Digit9] = 25, [PhysicalKey.Digit7] = 26, [PhysicalKey.Digit8] = 28, [PhysicalKey.Digit0] = 29, [PhysicalKey.O] = 31, [PhysicalKey.U] = 32, [PhysicalKey.I] = 34, [PhysicalKey.P] = 35,
        [PhysicalKey.L] = 37, [PhysicalKey.J] = 38, [PhysicalKey.K] = 40, [PhysicalKey.N] = 45, [PhysicalKey.M] = 46,
    };
    static readonly Dictionary<PhysicalKey, (int Code, string Name)> Named = new() { [PhysicalKey.Space] = (0x31, "Space"), [PhysicalKey.Enter] = (0x24, "↩"), [PhysicalKey.Period] = (0x2F, "."), [PhysicalKey.Comma] = (0x2B, ","), [PhysicalKey.Slash] = (0x2C, "/"), [PhysicalKey.Semicolon] = (0x29, ";"), [PhysicalKey.Quote] = (0x27, "'"), [PhysicalKey.Minus] = (0x1B, "-"), [PhysicalKey.Equal] = (0x18, "=") };
    static readonly Dictionary<PhysicalKey, int> Function = new() { [PhysicalKey.F1] = 0x7A, [PhysicalKey.F2] = 0x78, [PhysicalKey.F3] = 0x63, [PhysicalKey.F4] = 0x76, [PhysicalKey.F5] = 0x60, [PhysicalKey.F6] = 0x61, [PhysicalKey.F7] = 0x62, [PhysicalKey.F8] = 0x64, [PhysicalKey.F9] = 0x65, [PhysicalKey.F10] = 0x6D, [PhysicalKey.F11] = 0x67, [PhysicalKey.F12] = 0x6F };
}
