using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>The text field that has keyboard focus, as UI Automation reports it.</summary>
/// <param name="Id">Its UIA runtime id (stable while the element lives).</param>
/// <param name="BoundsPx">Screen rectangle in physical pixels.</param>
/// <param name="Value">Its text when that's cheap and allowed to read (a short plain edit box; never a password).</param>
internal sealed record FocusedField(string Id, TextFieldKind Kind, Rect BoundsPx, int ProcessId, string ControlType, string? Value);

/// <summary>
/// Follows keyboard focus across all apps with UI Automation's focus-changed event and tells which focused element
/// is a text field (Edit / editable Document / editable ComboBox; browsers expose web inputs such as YouTube's search
/// box the same way). Everything UIA runs on its own MTA thread (UIA calls must never block the UI thread, and some
/// apps answer slowly); results are posted to the UI thread. Properties come from a cache request with the event, so
/// a focus change costs one cross-process call. While a field is focused its position is re-read every 400 ms (it
/// moves when the page scrolls or the window moves).
/// One tracker is shared by the keyboard's auto-show and the text-field chip; it runs only while one of them wants it.
/// </summary>
internal sealed class FocusTracker
{
    public static FocusTracker Instance { get; } = new();

    readonly HashSet<object> _users = new();
    Thread? _thread;
    Dispatcher? _uiaDispatcher;
    AutomationElement? _current;
    Dispatcher? _ui;

    /// <summary>The focused text field (null: focus isn't in a text field). UI thread.</summary>
    public FocusedField? Current { get; private set; }
    /// <summary>When UI Automation reported the latest focus change (Environment.TickCount64, measured on arrival).</summary>
    public long CurrentSince { get; private set; }

    /// <summary>Focus moved (to a text field or away from one). UI thread.</summary>
    public event Action<FocusedField?>? FocusChanged;
    /// <summary>The focused field moved or resized. UI thread.</summary>
    public event Action<FocusedField>? BoundsChanged;

    /// <summary>Starts tracking for <paramref name="user"/> (several features can share it).</summary>
    public void Use(object user)
    {
        _ui ??= Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        if (!_users.Add(user) || _thread is not null) return;
        var ready = new ManualResetEventSlim();
        // Each start gets its own thread, handler and timer: a quick stop-then-start must not let the old thread's
        // clean-up remove the new thread's focus handler (UIA matches handlers by delegate equality).
        var run = new UiaRun();
        _run = run;
        _thread = new Thread(() =>
        {
            run.Dispatcher = Dispatcher.CurrentDispatcher;
            _uiaDispatcher = run.Dispatcher;
            ready.Set();
            try { Register(run); } catch (Exception ex) { Log.Warn("Focus tracking: " + ex.Message); }
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Arctolite UIA focus" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        ready.Wait(2000);
    }

    sealed class UiaRun
    {
        public Dispatcher? Dispatcher;
        public AutomationFocusChangedEventHandler? Handler;
        public System.Threading.Timer? Poll;
        public volatile bool Stopped;
    }

    UiaRun? _run;

    public void Release(object user)
    {
        if (!_users.Remove(user) || _users.Count > 0) return;
        var run = _run;
        _run = null;
        if (run is not null)
        {
            run.Stopped = true;
            lock (run) { run.Poll?.Dispose(); run.Poll = null; }
            run.Dispatcher?.BeginInvoke(() =>
            {
                // On the thread that added it (UIA handlers are removed where they were added).
                try { if (run.Handler is not null) Automation.RemoveAutomationFocusChangedEventHandler(run.Handler); } catch { }
                run.Handler = null;
                _current = null;
                run.Dispatcher.InvokeShutdown();
            });
        }
        _thread = null;
        _uiaDispatcher = null;
        Publish(null);
    }

    public bool Running => _thread is not null;

    void Register(UiaRun run)
    {
        if (run.Stopped) return;
        var cr = new CacheRequest { AutomationElementMode = AutomationElementMode.Full, TreeScope = TreeScope.Element };
        foreach (var p in new[] { AutomationElement.ControlTypeProperty, AutomationElement.IsEnabledProperty, AutomationElement.IsKeyboardFocusableProperty,
                     AutomationElement.IsPasswordProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.ProcessIdProperty,
                     AutomationElement.RuntimeIdProperty, AutomationElement.IsValuePatternAvailableProperty, AutomationElement.IsTextPatternAvailableProperty,
                     ValuePattern.IsReadOnlyProperty, AutomationElement.ClassNameProperty })
            cr.Add(p);
        using (cr.Activate())
        {
            run.Handler = (s, e) => { if (!run.Stopped) OnFocus(s, e); };
            Automation.AddAutomationFocusChangedEventHandler(run.Handler);
        }
        lock (run)
        {
            if (run.Stopped) return;
            // 3.19: armed only while a text field has focus (it used to tick every 400 ms all the time).
            run.Poll = new System.Threading.Timer(_ => { if (!run.Stopped) run.Dispatcher?.BeginInvoke(Poll); }, null, Timeout.Infinite, Timeout.Infinite);
            _polling = _current is not null;
            if (_polling) run.Poll.Change(400, 400);
        }
    }

    void OnFocus(object sender, AutomationFocusChangedEventArgs e)
    {
        // Raised on a UIA thread: hop to ours, newest only.
        var el = sender as AutomationElement;
        long at = Environment.TickCount64;
        _uiaDispatcher?.BeginInvoke(() => Evaluate(el, at));
    }

    long _seq;

    void Evaluate(AutomationElement? el, long at)
    {
        long seq = ++_seq;
        FocusedField? field = null;
        try
        {
            if (el is not null) field = Describe(el, cached: true);
        }
        catch (ElementNotAvailableException) { }
        catch (Exception ex) { Log.Info("Focus: " + ex.Message); }
        if (seq != _seq) return;
        _current = field is null ? null : el;
        SetPolling(_current is not null);
        Publish(field, at);
    }

    static T? Cached<T>(AutomationElement el, AutomationProperty p, bool cached)
    {
        try
        {
            var v = cached ? el.GetCachedPropertyValue(p, true) : el.GetCurrentPropertyValue(p, true);
            return v is T t ? t : default;
        }
        catch { return default; }
    }

    static FocusedField? Describe(AutomationElement el, bool cached)
    {
        var ct = Cached<ControlType>(el, AutomationElement.ControlTypeProperty, cached);
        if (ct is null) return null;
        string name = ct.ProgrammaticName.Replace("ControlType.", "");
        if (name is not ("Edit" or "Document" or "ComboBox")) return null;
        bool hasValue = Cached<bool>(el, AutomationElement.IsValuePatternAvailableProperty, cached);
        bool? ro = hasValue ? Cached<bool>(el, ValuePattern.IsReadOnlyProperty, cached) : null;
        var kind = TextFieldRules.Classify(name, Cached<bool>(el, AutomationElement.IsEnabledProperty, cached),
            Cached<bool>(el, AutomationElement.IsKeyboardFocusableProperty, cached), Cached<bool>(el, AutomationElement.IsPasswordProperty, cached),
            ro, Cached<bool>(el, AutomationElement.IsTextPatternAvailableProperty, cached));
        if (kind == TextFieldKind.None) return null;
        var rect = Cached<Rect>(el, AutomationElement.BoundingRectangleProperty, cached);
        int pid = Cached<int>(el, AutomationElement.ProcessIdProperty, cached);
        var rid = Cached<int[]>(el, AutomationElement.RuntimeIdProperty, cached);
        string id = rid is null ? pid + ":" + rect : string.Join(".", rid);
        // The text, only for plain edit boxes that answer quickly (dictation and auto-capitals use it).
        string? value = null;
        if (kind == TextFieldKind.Text && name == "Edit" && hasValue)
        {
            try
            {
                var v = el.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string;
                if (v is not null && v.Length <= 20_000) value = v;
            }
            catch { }
        }
        return new FocusedField(id, kind, rect, pid, name, value);
    }

    /// <summary>Re-reads the focused field's position (UIA thread).</summary>
    bool _polling;

    /// <summary>The bounds poll runs only while a text field has focus (on the UIA thread).</summary>
    void SetPolling(bool on)
    {
        if (on == _polling) return;
        var run = _run;
        if (run is null) return;
        lock (run)
        {
            if (run.Stopped || run.Poll is null) return;
            try { run.Poll.Change(on ? 400 : Timeout.Infinite, on ? 400 : Timeout.Infinite); _polling = on; } catch (ObjectDisposedException) { }
        }
    }

    void Poll()
    {
        var el = _current;
        if (el is null) return;
        try
        {
            var r = (Rect)el.GetCurrentPropertyValue(AutomationElement.BoundingRectangleProperty);
            _ui?.BeginInvoke(() =>
            {
                if (Current is not { } f || ReferenceEquals(el, _current) is false) return;
                if (Math.Abs(f.BoundsPx.X - r.X) < 1 && Math.Abs(f.BoundsPx.Y - r.Y) < 1 && Math.Abs(f.BoundsPx.Width - r.Width) < 1 && Math.Abs(f.BoundsPx.Height - r.Height) < 1) return;
                Current = f with { BoundsPx = r };
                BoundsChanged?.Invoke(Current);
            });
        }
        catch (ElementNotAvailableException)
        {
            // The field went away (its dialog closed, the page changed) without a focus event: no field now.
            if (!ReferenceEquals(el, _current)) return;
            _current = null;
            SetPolling(false);
            Publish(null, Environment.TickCount64);
        }
        catch { /* slow or busy app: try again on the next poll */ }
    }

    void Publish(FocusedField? field, long at = 0)
    {
        if (at == 0) at = Environment.TickCount64;
        _ui?.BeginInvoke(() =>
        {
            if (Equals(Current, field)) return;
            Current = field;
            CurrentSince = at;
            FocusChanged?.Invoke(field);
        });
    }

    /// <summary>Puts keyboard focus back on the current field (UIA SetFocus), e.g. before dictating into it.</summary>
    public Task<bool> FocusCurrentAsync()
    {
        var el = _current;
        var d = _uiaDispatcher;
        if (el is null || d is null) return Task.FromResult(false);
        var tcs = new TaskCompletionSource<bool>();
        d.BeginInvoke(() =>
        {
            try { el.SetFocus(); tcs.TrySetResult(true); }
            catch { tcs.TrySetResult(false); }
        });
        return tcs.Task;
    }
}

/// <summary>
/// Tells when a key is typed on a physical keyboard (raw input on a message-only window, RIDEV_INPUTSINK so it hears
/// keys for every app). Keys we inject with SendInput, and Windows' touch keyboard, come with no device handle, so they
/// don't count. Not a keyboard hook: nothing is delayed or seen beyond "a key was pressed".
/// </summary>
internal sealed class HardwareKeyboardMonitor : IDisposable
{
    public static HardwareKeyboardMonitor Instance { get; } = new();
    readonly HashSet<object> _users = new();
    HwndSource? _src;

    /// <summary>A physical key went down (UI thread).</summary>
    public event Action? KeyTyped;

    public void Use(object user)
    {
        if (!_users.Add(user) || _src is not null) return;
        try
        {
            _src = new HwndSource(new HwndSourceParameters("Arctolite raw keyboard") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, Width = 0, Height = 0, WindowStyle = 0 });
            _src.AddHook(Hook);
            var dev = new[] { new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 6, dwFlags = RIDEV_INPUTSINK, hwndTarget = _src.Handle } };
            if (!RegisterRawInputDevices(dev, 1, (uint)System.Runtime.InteropServices.Marshal.SizeOf<RAWINPUTDEVICE>()))
                Log.Warn("Raw keyboard input: error " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
        catch (Exception ex) { Log.Warn("Raw keyboard input: " + ex.Message); }
    }

    public void Release(object user)
    {
        if (!_users.Remove(user) || _users.Count > 0) return;
        Dispose();
    }

    long _last;

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return IntPtr.Zero;
        uint size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<RAWINPUTHEADER>();
        if (GetRawInputData(lParam, RID_HEADER, out var head, ref size, size) != uint.MaxValue
            && head.dwType == RIM_TYPEKEYBOARD && head.hDevice != IntPtr.Zero)
        {
            long now = Environment.TickCount64;
            if (now - _last > 120) { _last = now; KeyTyped?.Invoke(); }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_src is null) return;
        try
        {
            var dev = new[] { new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 6, dwFlags = RIDEV_REMOVE, hwndTarget = IntPtr.Zero } };
            RegisterRawInputDevices(dev, 1, (uint)System.Runtime.InteropServices.Marshal.SizeOf<RAWINPUTDEVICE>());
        }
        catch { }
        _src.Dispose();
        _src = null;
    }
}
