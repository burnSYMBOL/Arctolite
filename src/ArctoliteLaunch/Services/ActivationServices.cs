using System.IO.Pipes;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>A single system-wide hotkey registered with RegisterHotKey (never a keyboard hook).</summary>
public sealed class HotkeyService : IDisposable
{
    readonly int Id;
    readonly HwndSource _source;
    bool _registered;

    public event Action? Pressed;
    public string? LastError { get; private set; }

    public HotkeyService(HwndSource source, int id = 0x4C47 /* "LG" */)
    {
        Id = id;
        _source = source;
        _source.AddHook(Hook);
    }

    public bool Apply(bool enabled, int modifiers, int key)
    {
        Unregister();
        LastError = null;
        if (!enabled || key == 0 || modifiers == 0) return true;
        _registered = Native.RegisterHotKey(_source.Handle, Id, (uint)modifiers | Native.MOD_NOREPEAT, (uint)key);
        if (!_registered) LastError = $"{SettingsSanitizer.FormatHotkey(modifiers, key)} is already used by another app.";
        return _registered;
    }

    void Unregister()
    {
        if (_registered) Native.UnregisterHotKey(_source.Handle, Id);
        _registered = false;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && wParam.ToInt32() == Id)
        {
            handled = true;
            Platform.Efficiency.Wake("hotkey");
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose() { Unregister(); _source.RemoveHook(Hook); }
}

/// <summary>
/// Opens the launcher when the pointer rests in a chosen screen corner. Polls the cursor at 8 Hz only while
/// enabled and while the launcher is hidden — no global mouse hook.
/// </summary>
public sealed class HotCornerService
{
    readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    HotCorner _corner;
    int _delayMs;
    DateTime? _enteredAt;
    bool _firedThisVisit;

    public event Action? Triggered;

    public HotCornerService() => _timer.Tick += (_, _) => Tick();

    public void Configure(HotCorner corner, int delayMs, bool active)
    {
        _corner = corner;
        _delayMs = delayMs;
        if (corner != HotCorner.None && active) _timer.Start(); else _timer.Stop();
        _enteredAt = null;
    }

    void Tick()
    {
        if (!Native.GetCursorPos(out var p)) return;
        bool inCorner = false;
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var b = screen.Bounds;
            const int r = 3;
            bool left = p.X <= b.Left + r, right = p.X >= b.Right - 1 - r, top = p.Y <= b.Top + r, bottom = p.Y >= b.Bottom - 1 - r;
            if (p.X < b.Left || p.X >= b.Right || p.Y < b.Top || p.Y >= b.Bottom) continue;
            inCorner = _corner switch
            {
                HotCorner.TopLeft => left && top,
                HotCorner.TopRight => right && top,
                HotCorner.BottomLeft => left && bottom,
                HotCorner.BottomRight => right && bottom,
                _ => false,
            };
            break;
        }
        if (!inCorner) { _enteredAt = null; _firedThisVisit = false; return; }
        _enteredAt ??= DateTime.UtcNow;
        if (!_firedThisVisit && (DateTime.UtcNow - _enteredAt.Value).TotalMilliseconds >= _delayMs)
        {
            _firedThisVisit = true;
            Triggered?.Invoke();
        }
    }
}

/// <summary>
/// Tablet/laptop posture from the documented WM_SETTINGCHANGE "ConvertibleSlateMode" broadcast and
/// SM_CONVERTIBLESLATEMODE — the supported Windows 11 signal (not the removed Windows 10 tablet mode).
/// Also forwards display and theme changes.
/// </summary>
public sealed class SystemEventsHook : IDisposable
{
    readonly HwndSource _source;
    bool _lastTablet;

    public event Action<bool>? PostureChanged;   // true = tablet
    public event Action? DisplayChanged;
    public event Action? ThemeChanged;

    public SystemEventsHook(HwndSource source)
    {
        _source = source;
        _lastTablet = Native.IsTabletPosture();
        _source.AddHook(Hook);
    }

    /// <summary>The work area changed (the taskbar moved, resized or auto-hide toggled): WM_SETTINGCHANGE SPI_SETWORKAREA.</summary>
    public event Action? WorkAreaChanged;

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_SETTINGCHANGE && wParam == (IntPtr)0x002F /* SPI_SETWORKAREA */)
        {
            WorkAreaChanged?.Invoke();
        }
        else if (msg == Native.WM_SETTINGCHANGE && lParam != IntPtr.Zero)
        {
            var what = System.Runtime.InteropServices.Marshal.PtrToStringUni(lParam);
            if (what == "ConvertibleSlateMode")
            {
                var tablet = Native.IsTabletPosture();
                if (tablet != _lastTablet) { _lastTablet = tablet; PostureChanged?.Invoke(tablet); }
            }
            else if (what == "ImmersiveColorSet")
            {
                ThemeChanged?.Invoke();
            }
        }
        else if (msg == Native.WM_DISPLAYCHANGE)
        {
            DisplayChanged?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose() => _source.RemoveHook(Hook);
}

/// <summary>
/// Ensures one running instance. Later launches (desktop/taskbar shortcut, Start menu) send their command line
/// to the first instance through a per-user named pipe and exit.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly string _pipeName;
    CancellationTokenSource? _cts;

    public bool IsFirst { get; }

    public SingleInstance()
    {
        // Stable across processes (string.GetHashCode is randomised per process in .NET).
        var user = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Environment.UserDomainName + "\\" + Environment.UserName + (Storage.IsPortable ? "|" + Storage.ExeDir.ToLowerInvariant() : ""))))[..16];
        _pipeName = $"{Brand.Id}-" + user;
        _mutex = new Mutex(true, @"Local\" + _pipeName, out var created);
        IsFirst = created;
    }

    public void Listen(Action<string[]> onArgs)
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadToEndAsync(token);
                    var args = line.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(16).Select(a => a.Length > 300 ? a[..300] : a).ToArray();
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => onArgs(args));
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Warn("Instance pipe: " + ex.Message); await Task.Delay(500, CancellationToken.None); }
            }
        }, token);
    }

    public bool SendToFirst(string[] args)
    {
        try
        {
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(3000);
            using var writer = new StreamWriter(client);
            writer.Write(string.Join('\n', args.Length == 0 ? new[] { "--toggle" } : args));
            writer.Flush();
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { if (IsFirst) _mutex.ReleaseMutex(); } catch { }
        _mutex.Dispose();
    }
}
