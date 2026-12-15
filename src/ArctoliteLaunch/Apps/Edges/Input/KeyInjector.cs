using System.Runtime.InteropServices;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Input;

[Flags]
internal enum Mods { None = 0, Shift = 1, Ctrl = 2, Alt = 4, Win = 8 }

/// <summary>
/// Types into whatever app has keyboard focus, with SendInput: characters as Unicode (KEYEVENTF_UNICODE, so the
/// app's keyboard layout doesn't matter and emoji work), Enter, Backspace, Tab, arrows and shortcuts as real virtual
/// keys (apps handle those as keys, not characters). Each call is one SendInput batch, so a shortcut's modifiers can't
/// get mixed up with keys typed on the hardware keyboard at the same moment. Windows drops it for apps running as
/// administrator (unless we are too).
/// </summary>
internal static class KeyInjector
{
    public const ushort VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12,
        VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24,
        VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_INSERT = 0x2D, VK_DELETE = 0x2E, VK_LWIN = 0x5B;

    /// <summary>Marks our own input (dwExtraInfo) so it can be told apart if ever needed.</summary>
    public static readonly IntPtr Marker = new(0x41524354);

    /// <summary>Raised after we send input (the text-field helper ignores it as "typing").</summary>
    public static event Action? Sent;

    static bool IsExtended(ushort vk) => vk is VK_LEFT or VK_UP or VK_RIGHT or VK_DOWN or VK_HOME or VK_END or VK_PRIOR or VK_NEXT
        or VK_INSERT or VK_DELETE or VK_LWIN or 0x5C or 0x6F /* divide */ or 0xA3 or 0xA5;

    static INPUT Key(ushort vk, bool up)
    {
        uint flags = (up ? KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0);
        ushort scan = 0;
        try { scan = (ushort)MapVirtualKeyW(vk, 0 /* MAPVK_VK_TO_VSC */); } catch { }
        return new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Marker } } };
    }

    static INPUT Unit(char c, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0), dwExtraInfo = Marker } },
    };

    static bool Send(List<INPUT> list)
    {
        if (list.Count == 0) return true;
        var arr = list.ToArray();
        uint n = SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
        Sent?.Invoke();
        if (n != arr.Length) { Services.Log.Warn($"SendInput sent {n} of {arr.Length} (error {Marshal.GetLastWin32Error()})"); return false; }
        return true;
    }

    /// <summary>Types text. Line breaks become Enter, tabs Tab; everything else is Unicode.</summary>
    public static bool Type(string text)
    {
        if (string.IsNullOrEmpty(text)) return true;
        var list = new List<INPUT>(text.Length * 2);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') i++; list.Add(Key(VK_RETURN, false)); list.Add(Key(VK_RETURN, true)); continue; }
            if (c == '\n') { list.Add(Key(VK_RETURN, false)); list.Add(Key(VK_RETURN, true)); continue; }
            if (c == '\t') { list.Add(Key(VK_TAB, false)); list.Add(Key(VK_TAB, true)); continue; }
            // A surrogate pair (emoji): both halves down then up, which Windows turns into one WM_CHAR pair.
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                list.Add(Unit(c, false)); list.Add(Unit(text[i + 1], false));
                list.Add(Unit(c, true)); list.Add(Unit(text[i + 1], true));
                i++;
                continue;
            }
            list.Add(Unit(c, false));
            list.Add(Unit(c, true));
        }
        return Send(list);
    }

    /// <summary>Presses a virtual key <paramref name="times"/> times with modifiers held.</summary>
    public static bool Press(ushort vk, Mods mods = Mods.None, int times = 1)
    {
        var list = new List<INPUT>();
        AddMods(list, mods, false);
        for (int i = 0; i < Math.Max(1, times); i++) { list.Add(Key(vk, false)); list.Add(Key(vk, true)); }
        AddMods(list, mods, true);
        return Send(list);
    }

    /// <summary>A shortcut with a character (Ctrl+C, Win+V): the character's key in the foreground app's keyboard
    /// layout (so Ctrl+Z is right on AZERTY too).</summary>
    public static bool Chord(Mods mods, char ch)
    {
        ushort vk = VkFor(ch, out bool needsShift);
        if (vk == 0) return Type(ch.ToString());
        if (needsShift) mods |= Mods.Shift;
        return Press(vk, mods);
    }

    static ushort VkFor(char ch, out bool shift)
    {
        shift = false;
        try
        {
            var hkl = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));
            short r = VkKeyScanExW(ch, hkl);
            if (r != -1) { shift = (r & 0x100) != 0 && !char.IsLetter(ch); return (ushort)(r & 0xFF); }
        }
        catch { }
        char u = char.ToUpperInvariant(ch);
        if (u is >= 'A' and <= 'Z' or >= '0' and <= '9') return u;
        return 0;
    }

    static void AddMods(List<INPUT> list, Mods mods, bool up)
    {
        var order = new (Mods m, ushort vk)[] { (Mods.Ctrl, VK_CONTROL), (Mods.Alt, VK_MENU), (Mods.Shift, VK_SHIFT), (Mods.Win, VK_LWIN) };
        if (up) Array.Reverse(order);
        foreach (var (m, vk) in order) if ((mods & m) != 0) list.Add(Key(vk, up));
    }
}
