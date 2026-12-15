using System.Runtime.InteropServices;
using System.Windows.Interop;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// Recent text copied to the clipboard, for the keyboard's clipboard row (in memory only, never saved). Listens with
/// AddClipboardFormatListener while the keyboard exists. Copies that password managers mark as private
/// ("ExcludeClipboardContentFromMonitorProcessing" / "CanIncludeInClipboardHistory" = 0) are skipped.
/// Pasting puts the text back on the clipboard and sends Ctrl+V.
/// </summary>
internal static class ClipboardRecents
{
    static HwndSource? _src;
    static readonly List<string> Items = new();
    static uint _exclude, _history;

    public static IReadOnlyList<string> Recent => Items;
    public static event Action? Changed;

    public static void Start()
    {
        if (_src is not null) return;
        try
        {
            _exclude = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
            _history = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
            _src = new HwndSource(new HwndSourceParameters("Arctolite clipboard") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
            _src.AddHook(Hook);
            AddClipboardFormatListener(_src.Handle);
            Read();
        }
        catch (Exception ex) { Log.Warn("Clipboard row: " + ex.Message); }
    }

    public static void Stop()
    {
        if (_src is null) return;
        try { RemoveClipboardFormatListener(_src.Handle); } catch { }
        _src.Dispose();
        _src = null;
        Items.Clear();
    }

    static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) _src?.Dispatcher.BeginInvoke(Read); // read after the copying app has closed the clipboard
        return IntPtr.Zero;
    }

    static void Read()
    {
        try
        {
            if (_exclude != 0 && IsClipboardFormatAvailable(_exclude)) return;
            if (_history != 0 && IsClipboardFormatAvailable(_history)) return; // only set (to 0) by apps that don't want it kept
            if (!System.Windows.Clipboard.ContainsText()) return;
            var t = System.Windows.Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(t) || t.Length > 4000) return;
            Items.Remove(t);
            Items.Insert(0, t);
            if (Items.Count > 8) Items.RemoveRange(8, Items.Count - 8);
            Changed?.Invoke();
        }
        catch (COMException) { /* someone else has the clipboard open */ }
        catch (Exception ex) { Log.Info("Clipboard row read: " + ex.Message); }
    }

    /// <summary>Pastes <paramref name="text"/> into the focused app.</summary>
    public static void Paste(string text)
    {
        try { System.Windows.Clipboard.SetText(text); }
        catch (Exception ex) { Log.Info("Clipboard row set: " + ex.Message); KeyInjector.Type(text); return; }
        KeyInjector.Chord(Mods.Ctrl, 'v');
    }
}

/// <summary>Key click sound (made in memory; played with PlaySound so it never blocks).</summary>
internal static class KeySound
{
    static GCHandle _pin;
    static byte[]? _wav;

    public static void Play()
    {
        try
        {
            if (_wav is null) { _wav = ClickSound.Wav(); _pin = GCHandle.Alloc(_wav, GCHandleType.Pinned); }
            PlaySound(_pin.AddrOfPinnedObject(), IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch { }
    }
}
