using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using Microsoft.Win32;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// The on-screen keyboard, voice dictation, speech-to-text and handwriting for any text field. Init() registers
/// their SystemActions ("keyboard.show", "keyboard.toggle", "keyboard.hide", "dictation.toggle", "handwriting.show",
/// "texthelper.toggle"), their FeatureHub settings pages and the resident part (focus following for the keyboard's
/// auto-show and the text-field chip, which only runs while one of them is on).
/// </summary>
public static class InputFeatures
{
    static bool _done;

    public static void Init()
    {
        if (_done) return;
        _done = true;

        SystemActions.Register(new SystemAction("keyboard.show", "Show keyboard", "Input", "", () => KeyboardWindow.ShowKeyboard(FocusTracker.Instance.Current)));
        SystemActions.Register(new SystemAction("keyboard.toggle", "Keyboard", "Input", "", () => KeyboardWindow.Toggle()));
        SystemActions.Register(new SystemAction("keyboard.hide", "Hide keyboard", "Input", "", () => { KeyboardDismissed(); KeyboardWindow.HideKeyboard(); }));
        SystemActions.Register(new SystemAction("dictation.toggle", "Dictate", "Input", "", () => _ = DictationController.Toggle()) { IsAvailable = () => InputNative.HasMicrophone });
        SystemActions.Register(new SystemAction("handwriting.show", "Handwriting", "Input", "", () => HandwritingWindow.ShowPad(FocusTracker.Instance.Current)));
        SystemActions.Register(new SystemAction("texthelper.toggle", "Text field helper on/off", "Input", "", () =>
        {
            InputStore.Update(s => s.Helper.Enabled = !InputStore.HelperOn);
            ApplyResident();
        }));

        FeatureHub.AddPage(new FeatureHub.Page("keyboard", "Keyboard", "", "An iPad-style keyboard that types into any app.", InputPages.Keyboard));
        FeatureHub.AddPage(new FeatureHub.Page("dictation", "Dictation", "", "Speak and it's typed into the focused field.", InputPages.Dictation));
        FeatureHub.AddPage(new FeatureHub.Page("texthelper", "Text-field helper", "", "A mic and pen chip beside the text field you're in.", InputPages.Helper));
        FeatureHub.AddPage(new FeatureHub.Page("handwriting", "Handwriting", "", "Write with a pen or finger; it's typed for you.", InputPages.Handwriting));

        // 3.21.1: Arctolite's keyboard is off by default. A PC where it used to stop Windows' own from opening by
        // itself gets Windows' setting back (once ours is switched on again, it's taken over again).
        try
        {
            var ks = InputStore.S.Keyboard;
            if (!ks.UseArctoliteKeyboard && ks.ReplaceWindowsKeyboard)
            {
                WindowsTouchKeyboard.Replace(false);
                Log.Note("Keyboard: Arctolite's keyboard is off by default now; Windows' touch keyboard opens by itself again");
            }
        }
        catch (Exception ex) { Log.Warn("Keyboard default: " + ex.Message); }

        EdgesApp.AddOwnedResident("input.follow", () => { _resident = true; ApplyResident(); }, () => { _resident = false; ApplyResident(); });
        InputStore.Changed += ApplyResident;
    }

    static bool _resident;
    static bool _autoRunning;
    static readonly object AutoUser = new();
    static readonly KeyboardAutoShow Auto = new();
    static System.Windows.Threading.DispatcherTimer? _autoTick;
    static bool _autoShowing; // ShowKeyboard is being called by the auto-show itself
    static bool _visibilityHooked;

    /// <summary>Starts or stops the parts that follow focus, to match the settings.</summary>
    internal static void ApplyResident()
    {
        if (_resident && InputStore.HelperOn) TextFieldChip.Start(); else TextFieldChip.Stop();
        // Only reacts to taps, so it only runs where there's a touchscreen or pen to tap with.
        bool auto = _resident && InputStore.AutoKeyboardOn && InputNative.HasTouchOrPen;
        Auto.Enabled = auto;
        if (auto && !_autoRunning) StartAuto();
        else if (!auto && _autoRunning) StopAuto();
    }

    static void StartAuto()
    {
        _autoRunning = true;
        if (!_visibilityHooked)
        {
            _visibilityHooked = true;
            KeyboardWindow.VisibilityChanged += v => { if (!v) Auto.Hidden(); };
        }
        FocusTracker.Instance.Use(AutoUser);
        HardwareKeyboardMonitor.Instance.Use(AutoUser);
        PointerMonitor.Instance.Use(AutoUser, mouse: true); // 3.22.2: the only user that needs mouse presses
        FocusTracker.Instance.FocusChanged += AutoFocus;
        FocusTracker.Instance.BoundsChanged += AutoMoved;
        HardwareKeyboardMonitor.Instance.KeyTyped += AutoHardware;
        PointerMonitor.Instance.Pressed += AutoPressed;
        PointerMonitor.Instance.OwnPressed += AutoOwnPressed;
        PointerMonitor.Instance.TapEnded += AutoTapEnded;
        _autoTick ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(50), System.Windows.Threading.DispatcherPriority.Background, (_, _) => AutoUpdate(), System.Windows.Threading.Dispatcher.CurrentDispatcher);
        _autoTick.Start();
        if (FocusTracker.Instance.Current is { } f) AutoFocus(f);
    }

    static void StopAuto()
    {
        _autoRunning = false;
        FocusTracker.Instance.FocusChanged -= AutoFocus;
        FocusTracker.Instance.BoundsChanged -= AutoMoved;
        HardwareKeyboardMonitor.Instance.KeyTyped -= AutoHardware;
        PointerMonitor.Instance.Pressed -= AutoPressed;
        PointerMonitor.Instance.OwnPressed -= AutoOwnPressed;
        PointerMonitor.Instance.TapEnded -= AutoTapEnded;
        FocusTracker.Instance.Release(AutoUser);
        HardwareKeyboardMonitor.Instance.Release(AutoUser);
        PointerMonitor.Instance.Release(AutoUser);
        _autoTick?.Stop();
        // An automatically opened keyboard goes with the setting; one the user opened stays.
        if (Auto.Owner == KeyboardOwner.Auto) KeyboardWindow.HideKeyboard();
        Auto.Hidden();
        Auto.Focus(null, default, false, false, Environment.TickCount64);
    }

    static Box ToBox(System.Windows.Rect r) => r.IsEmpty ? default : new Box(r.X, r.Y, r.Width, r.Height);

    static void AutoFocus(FocusedField? f)
    {
        long at = FocusTracker.Instance.CurrentSince;
        if (at == 0) at = Environment.TickCount64;
        if (f is null) { Auto.Focus(null, default, false, false, at); AutoUpdate(); return; }
        double scale = 1;
        try { if (!f.BoundsPx.IsEmpty) scale = InputNative.MonitorAt((int)(f.BoundsPx.X + f.BoundsPx.Width / 2), (int)(f.BoundsPx.Y + f.BoundsPx.Height / 2)).Scale; } catch { }
        // Arctolite's own windows: the tap must land on the field (a tap that opened Settings doesn't count for its
        // search box). In this process WPF tells us where the tap was; in another Arctolite process the cursor does.
        bool own = f.ProcessId == Environment.ProcessId || IsArctolite(f.ProcessId);
        (double, double)? cursor = null;
        if (own && f.ProcessId != Environment.ProcessId && InputNative.GetCursorPos(out var cp)) cursor = (cp.X, cp.Y);
        Auto.Focus(f.Id, ToBox(f.BoundsPx), FieldShape.IsSingleLine(f.ControlType, f.BoundsPx.IsEmpty ? 0 : f.BoundsPx.Height, scale),
            own, at, cursor);
        AutoUpdate();
    }

    static readonly Dictionary<int, bool> ArctolitePids = new();

    static bool IsArctolite(int pid)
    {
        if (pid <= 0) return false;
        if (ArctolitePids.TryGetValue(pid, out var known)) return known;
        bool yes = false;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            yes = string.Equals(p.ProcessName, me.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch { }
        if (ArctolitePids.Count > 200) ArctolitePids.Clear();
        ArctolitePids[pid] = yes;
        return yes;
    }

    static void AutoMoved(FocusedField f) => Auto.Moved(ToBox(f.BoundsPx));

    static void AutoPressed(InputSource kind, long at) => Auto.Input(kind, at);

    static void AutoOwnPressed(InputSource kind, System.Windows.Point p, long at) => Auto.OwnPress(kind, p.X, p.Y, at);

    static void AutoTapEnded(InputSource kind, System.Windows.Point? p, long start, long end)
    {
        Auto.TapEnded(p?.X, p?.Y, start, end);
        AutoUpdate();
    }

    static void AutoHardware() => Apply(Auto.HardwareKey(Environment.TickCount64));

    static void AutoUpdate() => Apply(Auto.Tick(Environment.TickCount64));

    static void Apply(KeyboardCommand c)
    {
        switch (c)
        {
            case KeyboardCommand.Show:
                // Already up. (3.21.1: Windows' own no longer wins: ShowKeyboard closes it and shows ours.)
                if (KeyboardWindow.IsShown || !InputStore.OwnKeyboard) { Auto.Hidden(); return; }
                _autoShowing = true;
                try { KeyboardWindow.ShowKeyboard(FocusTracker.Instance.Current); }
                finally { _autoShowing = false; }
                break;
            case KeyboardCommand.Hide:
                KeyboardWindow.HideKeyboard();
                break;
        }
    }

    /// <summary>The keyboard was shown (KeyboardWindow tells us): anything but the auto-show is the user's own.</summary>
    internal static void KeyboardShown()
    {
        if (!_autoShowing) Auto.ShownByUser();
    }

    /// <summary>Enter was pressed on the keyboard: a finished single-line field (search, address) closes it if it opened itself.</summary>
    internal static void FieldSubmitted()
    {
        if (!_autoRunning) return;
        var c = Auto.Submitted();
        if (c == KeyboardCommand.Hide)
            // Let the key reach the app first.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(KeyboardWindow.HideKeyboard, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>The user closed the keyboard.</summary>
    internal static void KeyboardDismissed() => Auto.Hidden();
}

/// <summary>
/// Windows' own touch keyboard: whether it's showing, and turning off its automatic appearance when the user would
/// rather have ours. Windows keeps that choice under HKCU\Software\Microsoft\TabletTip\1.7: EnableDesktopModeAutoInvoke
/// (Windows 10: "show the touch keyboard when not in tablet mode and there's no keyboard attached") and
/// TouchKeyboardTapInvoke (Windows 11's "Show the touch keyboard": 0 never, 1 when no keyboard attached, 2 always).
/// The previous values are saved and put back when the option is turned off.
/// </summary>
internal static class WindowsTouchKeyboard
{
    const string Key = @"Software\Microsoft\TabletTip\1.7";

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    public static bool IsVisible()
    {
        try
        {
            var classic = InputNative.FindWindowW("IPTip_Main_Window", null);
            if (classic != IntPtr.Zero && InputNative.IsWindowVisible(classic) && !Cloaked(classic)) return true;
            var modern = InputNative.FindWindowW("Windows.UI.Core.CoreWindow", "Windows Input Experience");
            if (modern != IntPtr.Zero && InputNative.IsWindowVisible(modern) && !Cloaked(modern) && InputNative.GetWindowRect(modern, out var r) && r.H > 100) return true;
        }
        catch { }
        return false;
    }

    static bool Cloaked(IntPtr h) => DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int c, 4) == 0 && c != 0;

    // ───────── 3.21.1: showing and hiding it (ITipInvocation, the way Windows' own taskbar button does) ─────────

    [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITipInvocation { void Toggle(IntPtr hwnd); }

    static readonly Guid UIHostNoLaunch = new("4ce576fa-83dc-4f88-951c-9d0782b4e376");

    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();

    /// <summary>Opens Windows' touch keyboard (nothing when it's already up).</summary>
    public static void Show() => Run(show: true);

    /// <summary>Closes Windows' touch keyboard (nothing when it isn't up).</summary>
    public static void Hide() => Run(show: false);

    public static void Toggle() => Run(show: null);

    /// <summary>
    /// COM on its own STA thread with a time limit (never on the UI thread): toggles the keyboard when it's in the
    /// wrong state. When its host isn't running yet, TabTip.exe is started (which opens it).
    /// </summary>
    static void Run(bool? show)
    {
        var t = new Thread(() =>
        {
            try
            {
                bool up = IsVisible();
                if (show is { } want && want == up) return;
                try
                {
                    var type = Type.GetTypeFromCLSID(UIHostNoLaunch, true)!;
                    var tip = (ITipInvocation)Activator.CreateInstance(type)!;
                    try { tip.Toggle(GetDesktopWindow()); }
                    finally { try { Marshal.ReleaseComObject(tip); } catch { } }
                }
                catch (COMException) when (show != false)
                {
                    // The keyboard's host isn't running: starting it opens the keyboard.
                    var exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), @"microsoft shared\ink\TabTip.exe");
                    if (System.IO.File.Exists(exe)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
                    else Log.Note("Windows touch keyboard: not found on this PC");
                }
            }
            catch (Exception ex) { Log.Note("Windows touch keyboard: " + ex.Message); }
        }) { IsBackground = true, Name = "Windows touch keyboard" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); // never waited for: the UI thread doesn't block on COM
    }

    /// <summary>Turns Windows' automatic touch keyboard off (true) or restores it (false).</summary>
    public static void Replace(bool ours)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            var s = InputStore.S.Keyboard;
            if (ours)
            {
                s.SavedWindowsAutoInvoke ??= Pack(k.GetValue("EnableDesktopModeAutoInvoke") as int?, k.GetValue("TouchKeyboardTapInvoke") as int?);
                k.SetValue("EnableDesktopModeAutoInvoke", 0, RegistryValueKind.DWord);
                k.SetValue("TouchKeyboardTapInvoke", 0, RegistryValueKind.DWord);
            }
            else if (s.SavedWindowsAutoInvoke is { } saved)
            {
                var (a, b) = Unpack(saved);
                if (a is { } av) k.SetValue("EnableDesktopModeAutoInvoke", av, RegistryValueKind.DWord); else k.DeleteValue("EnableDesktopModeAutoInvoke", false);
                if (b is { } bv) k.SetValue("TouchKeyboardTapInvoke", bv, RegistryValueKind.DWord); else k.DeleteValue("TouchKeyboardTapInvoke", false);
                s.SavedWindowsAutoInvoke = null;
            }
            s.ReplaceWindowsKeyboard = ours;
            InputStore.Save();
        }
        catch (Exception ex) { Log.Warn("Touch keyboard setting: " + ex.Message); }
    }

    // Two optional small values in one int: (a+1)*16 + (b+1), each -1 when the value wasn't there.
    static int Pack(int? a, int? b) => ((a ?? -1) + 1) * 16 + ((b ?? -1) + 1);
    static (int?, int?) Unpack(int v)
    {
        int a = v / 16 - 1, b = v % 16 - 1;
        return (a < 0 ? null : a, b < 0 ? null : b);
    }
}
