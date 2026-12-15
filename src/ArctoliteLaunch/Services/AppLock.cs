using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.UI;
using Windows.Security.Credentials.UI;

namespace Arctolite.Services;

/// <summary>
/// Locked and hidden apps (like "Require Face ID" on iPhone). Unlocking asks Windows Hello (face, fingerprint or the
/// Windows PIN) when the PC has it and it's switched on, and otherwise — or when Hello is cancelled and a PIN is set —
/// an Arctolite PIN of 4 to 8 digits. Only a salted PBKDF2 hash of that PIN is kept (Settings › Privacy).
/// </summary>
public sealed class AppLock
{
    readonly Func<AppSettings> _settings;
    readonly Action _save;
    readonly SheetHost _sheets;
    readonly Func<IntPtr> _hwnd;
    readonly Action<string> _toast;
    readonly Func<IDisposable>? _holdOpen;
    int _failures;
    DateTime _blockedUntil;
    bool? _helloAvailable;
    DateTime _helloCheckedAt;

    /// <param name="holdOpen">Keeps the launcher open (and lets the Windows Hello window come in front) until disposed.</param>
    public AppLock(Func<AppSettings> settings, Action save, SheetHost sheets, Func<IntPtr> hwnd, Action<string> toast, Func<IDisposable>? holdOpen = null)
    {
        _settings = settings; _save = save; _sheets = sheets; _hwnd = hwnd; _toast = toast; _holdOpen = holdOpen;
    }

    PrivacySettings P => _settings().Privacy;

    /// <summary>The hidden-apps list was unlocked; it locks again when the launcher is tucked away.</summary>
    public bool HiddenUnlocked { get; private set; }
    public void Relock() => HiddenUnlocked = false;

    public bool HasPin => P.PinHash is not null;
    public bool IsLocked(string appId) => P.LockedApps.Contains(appId, StringComparer.OrdinalIgnoreCase);
    /// <summary>Whether there's any way to unlock (Hello switched on and present, or a PIN).</summary>
    public async Task<bool> CanLockAsync() => HasPin || P.UseWindowsHello && await HelloAvailableAsync();

    /// <summary>Is Windows Hello set up on this PC (checked at most once a minute)?</summary>
    public async Task<bool> HelloAvailableAsync()
    {
        if (_helloAvailable is { } known && DateTime.UtcNow - _helloCheckedAt < TimeSpan.FromMinutes(1)) return known;
        try { _helloAvailable = await UserConsentVerifier.CheckAvailabilityAsync() == UserConsentVerifierAvailability.Available; }
        catch (Exception ex) { Log.Info("Windows Hello check: " + ex.Message); _helloAvailable = false; }
        _helloCheckedAt = DateTime.UtcNow;
        return _helloAvailable.Value;
    }

    /// <summary>
    /// Windows Hello in front of the launcher window. A desktop app has to name its window
    /// (IUserConsentVerifierInterop::RequestVerificationForWindowAsync) — the plain RequestVerificationAsync has no
    /// window to attach to and fails or hides behind. True = verified, false = cancelled, null = Hello can't be used.
    /// </summary>
    async Task<bool?> HelloAsync(string message)
    {
        var hwnd = _hwnd();
        if (hwnd == IntPtr.Zero) return null;
        // The Hello window belongs to another process: while it's up, the launcher mustn't tuck itself away for losing
        // focus, nor stay on top of it.
        using var hold = _holdOpen?.Invoke();
        try
        {
            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(hwnd, message);
            return result switch
            {
                UserConsentVerificationResult.Verified => true,
                UserConsentVerificationResult.Canceled => false,
                UserConsentVerificationResult.RetriesExhausted => false,
                _ => null, // device not present / not configured / disabled by policy / busy
            };
        }
        catch (Exception ex) { Log.Info("Windows Hello: " + ex.Message); return null; }
    }

    /// <summary>Asks to unlock. True when Windows Hello or the PIN said yes.</summary>
    public async Task<bool> UnlockAsync(string reason)
    {
        if (P.UseWindowsHello && await HelloAvailableAsync())
        {
            var hello = await HelloAsync(reason);
            if (hello == true) return true;
            if (!HasPin) { if (hello is null) _toast("Windows Hello isn't working right now. Set an app-lock PIN in Settings › Privacy."); return false; }
        }
        if (!HasPin) { _toast("Set a PIN (or turn on Windows Hello) in Settings › Privacy first."); return false; }
        return await AskPinAsync(reason);
    }

    /// <summary>Unlocks the hidden-apps list (no question when nothing protects it).</summary>
    public async Task<bool> UnlockHiddenAsync()
    {
        if (HiddenUnlocked || !P.HiddenNeedsUnlock || !await CanLockAsync()) return HiddenUnlocked = true;
        return HiddenUnlocked = await UnlockAsync("Show hidden apps");
    }

    // ───────── PIN ─────────

    async Task<bool> AskPinAsync(string reason)
    {
        if (DateTime.UtcNow < _blockedUntil)
        {
            _toast($"Too many wrong PINs. Try again in {Math.Ceiling((_blockedUntil - DateTime.UtcNow).TotalSeconds)} seconds.");
            return false;
        }
        var pin = await PinPad(reason, "Enter your app-lock PIN", check: p =>
        {
            if (PinHasher.Verify(p, P.PinHash)) { _failures = 0; return null; }
            _failures++;
            if (_failures >= 5) { _blockedUntil = DateTime.UtcNow.AddSeconds(30 * (_failures - 4)); return "close"; }
            return $"Wrong PIN. {5 - _failures} tr{(5 - _failures == 1 ? "y" : "ies")} left.";
        });
        if (pin is null && DateTime.UtcNow < _blockedUntil) _toast("Too many wrong PINs. Wait a moment and try again.");
        return pin is not null;
    }

    /// <summary>Sets a new PIN (asking for the current one first, if there is one). True when a PIN was saved.</summary>
    public async Task<bool> SetPinAsync()
    {
        if (HasPin && !await AskPinAsync("Enter your current PIN to change it")) return false;
        var first = await PinPad("New PIN", "4 to 8 digits", check: p => PinHasher.IsValidPin(p) ? null : "Use 4 to 8 digits.");
        if (first is null) return false;
        var again = await PinPad("Confirm PIN", "Enter the same PIN again", check: p => p == first ? null : "The PINs don't match. Try again.");
        if (again is null) return false;
        P.PinHash = PinHasher.Hash(first);
        _save();
        _toast("App-lock PIN saved");
        return true;
    }

    public async Task<bool> RemovePinAsync()
    {
        if (!HasPin) return true;
        if (!await AskPinAsync("Enter your PIN to remove it")) return false;
        P.PinHash = null;
        _save();
        return true;
    }

    /// <summary>
    /// A big iPhone-style keypad: dots for the digits typed, 0–9, delete and OK (the keyboard works too).
    /// <paramref name="check"/> returns null to accept, a message to try again, or "close" to give up.
    /// </summary>
    Task<string?> PinPad(string title, string subtitle, Func<string, string?> check)
    {
        return _sheets.Show<string?>(done =>
        {
            var pin = "";
            var root = new StackPanel { Focusable = true, FocusVisualStyle = null };
            var header = SheetHost.Header(title, subtitle);
            header.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var t in header.Children.OfType<TextBlock>()) t.TextAlignment = TextAlignment.Center;
            root.Children.Add(header);
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8), Height = 18 };
            var shake = new TranslateTransform();
            dots.RenderTransform = shake;
            root.Children.Add(dots);
            var message = Ui.Text(" ", 13.5, Theme.Danger);
            message.HorizontalAlignment = HorizontalAlignment.Center;
            message.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(message);
            void Draw()
            {
                dots.Children.Clear();
                int n = Math.Max(4, pin.Length);
                for (int i = 0; i < n; i++)
                    dots.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(7, 0, 7, 0), BorderBrush = Theme.Text, BorderThickness = new Thickness(1.5), Background = i < pin.Length ? Theme.Text : Brushes.Transparent });
                System.Windows.Automation.AutomationProperties.SetName(dots, $"{pin.Length} digits entered");
            }
            void Submit()
            {
                if (pin.Length < 4) { message.Text = "Use at least 4 digits."; return; }
                var r = check(pin);
                if (r is null) { done(pin); return; }
                if (r == "close") { done(null); return; }
                message.Text = r;
                pin = "";
                Draw();
                var a = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(360) };
                foreach (var (x, ms) in new[] { (-14.0, 60), (12.0, 120), (-8.0, 190), (6.0, 250), (0.0, 360) })
                    a.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(x, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
                shake.BeginAnimation(TranslateTransform.XProperty, a);
            }
            void Digit(char c) { if (pin.Length < 8) { pin += c; message.Text = " "; Draw(); } }
            void Back() { if (pin.Length > 0) { pin = pin[..^1]; Draw(); } }

            var pad = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            for (int r = 0; r < 4; r++) pad.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < 3; c++) pad.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            GlassButton PadKey(string? glyph, string? text, int row, int col, Action act, bool accent = false)
            {
                var b = new GlassButton(glyph, text, accent: accent, glyphSize: 20, circle: true) { Width = 74, Height = 74, Margin = new Thickness(8), Padding = new Thickness(0) };
                if (text is not null) foreach (var t in ((Panel)b.Child).Children.OfType<TextBlock>()) { t.FontSize = Theme.Fs(28); t.FontWeight = FontWeights.Normal; t.Margin = new Thickness(0); }
                b.Click += act;
                Grid.SetRow(b, row); Grid.SetColumn(b, col);
                pad.Children.Add(b);
                return b;
            }
            for (int d = 1; d <= 9; d++) { char ch = (char)('0' + d);  PadKey(null, d.ToString(), (d - 1) / 3, (d - 1) % 3, () => Digit(ch)); }
            System.Windows.Automation.AutomationProperties.SetName(PadKey("", null, 3, 0, Back), "Delete");
             PadKey(null, "0", 3, 1, () => Digit('0'));
            System.Windows.Automation.AutomationProperties.SetName(PadKey("", null, 3, 2, Submit, accent: true), "OK");
            root.Children.Add(pad);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var buttons = SheetHost.Buttons(cancel);
            buttons.HorizontalAlignment = HorizontalAlignment.Center;
            root.Children.Add(buttons);
            root.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is >= Key.D0 and <= Key.D9) { Digit((char)('0' + (e.Key - Key.D0))); e.Handled = true; }
                else if (e.Key is >= Key.NumPad0 and <= Key.NumPad9) { Digit((char)('0' + (e.Key - Key.NumPad0))); e.Handled = true; }
                else if (e.Key == Key.Back) { Back(); e.Handled = true; }
                else if (e.Key == Key.Enter) { Submit(); e.Handled = true; }
            };
            root.Loaded += (_, _) => root.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { root.Focus(); Keyboard.Focus(root); });
            Draw();
            return root;
        }, 400);
    }
}
