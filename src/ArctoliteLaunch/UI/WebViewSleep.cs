using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Visibility;
using Arctolite.Services;
using Arctolite.UI.Seen;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI;

/// <summary>
/// 3.18 memory: a WebView2 nobody can see (its window minimised, hidden, covered or on another desktop, or its page
/// collapsed) gives memory back. Unseen: <see cref="CoreWebView2.MemoryUsageTargetLevel"/> Low at once; after 30 s the
/// view is hidden (so the controller's IsVisible is false, which TrySuspendAsync needs) and suspended. Seen again: shown,
/// resumed and Normal before anyone can look at it. Never while it plays audio, downloads or the host says it's busy
/// (<see cref="WebViewSleepPolicy"/>, Core, tested). Settings › Advanced › Compatibility rendering keeps it all running.
///
/// <paramref name="watched"/> in <see cref="Attach"/> is the element whose visibility counts — a container that holds
/// the view, never the view itself (hiding the view would otherwise look like "unseen" forever).
/// </summary>
internal sealed class WebViewSleep
{
    readonly Func<FrameworkElement?> _target;
    readonly Func<bool>? _busy;
    readonly Func<bool>? _keepHidden;
    readonly DispatcherTimer _timer;
    readonly PresenceWatch _watch;
    DateTime _unseenSince;
    FrameworkElement? _asleep;      // the view this suspended
    bool _hidIt;            // and hid to do so
    FrameworkElement? _lowered;     // the view this set to Low
    bool _trying;
    bool _hadFocus;         // the view was its window's focused element when it was hidden

    static readonly ConditionalWeakTable<CoreWebView2, DownloadCount> Downloads = new();
    sealed class DownloadCount { public int Active; }

    WebViewSleep(FrameworkElement watched, Func<FrameworkElement?> target, Func<bool>? busy, Func<bool>? keepHidden)
    {
        _target = target;
        _busy = busy;
        _keepHidden = keepHidden;
        _timer = new DispatcherTimer(DispatcherPriority.Background, watched.Dispatcher) { Interval = WebViewSleepPolicy.CurrentSuspendAfter }; // 3.18 review: half on a Light PC
        _timer.Tick += (_, _) => { _timer.Stop(); _ = TrySleepAsync(); };
        _watch = PresenceWatch.Attach(watched, OnSeen);
        // 3.18 review: the window being activated (a click on it, Alt+Tab, the taskbar) wakes the view at once, before
        // that input is handled, even if the presence events haven't caught up yet.
        void HookActivated()
        {
            if (_activationHooked || Window.GetWindow(watched) is not { } w) return;
            _activationHooked = true;
            w.Activated += (_, _) => { if (_asleep is not null) { _timer.Stop(); Wake(); } };
        }
        try { HookActivated(); watched.Loaded += (_, _) => HookActivated(); }
        catch (Exception ex) { Log.Info("WebView sleep activation: " + ex.Message); }
    }

    bool _activationHooked;

    /// <summary>
    /// Puts <paramref name="target"/>'s view to rest while <paramref name="watched"/> can't be seen. Never throws.
    /// <paramref name="keepHidden"/>: the host hid the view itself meanwhile (a sheet over it): waking leaves it hidden.
    /// </summary>
    public static WebViewSleep? Attach(FrameworkElement watched, Func<FrameworkElement?> target, Func<bool>? busy = null, Func<bool>? keepHidden = null)
    {
        try { return new WebViewSleep(watched, target, busy, keepHidden); }
        catch (Exception ex) { Log.Warn("WebView sleep: " + ex.Message); return null; }
    }

    /// <summary>The same, for one view inside <paramref name="watched"/>.</summary>
    public static WebViewSleep? Attach(FrameworkElement watched, FrameworkElement view, Func<bool>? busy = null, Func<bool>? keepHidden = null) => Attach(watched, () => view, busy, keepHidden);

    bool KeepHidden()
    {
        try { return _keepHidden?.Invoke() == true; } catch (Exception) { return false; }
    }

    /// <summary>Counts the view's downloads (call once its CoreWebView2 exists; a download in progress keeps it awake).</summary>
    public static void TrackDownloads(CoreWebView2 core)
    {
        try
        {
            if (Downloads.TryGetValue(core, out _)) return;
            var count = Downloads.GetOrCreateValue(core);
            core.DownloadStarting += (_, e) =>
            {
                if (e.Cancel) return;
                var op = e.DownloadOperation;
                Interlocked.Increment(ref count.Active);
                int done = 0;
                op.StateChanged += (_, _) =>
                {
                    if (op.State != CoreWebView2DownloadState.InProgress && Interlocked.Exchange(ref done, 1) == 0) Interlocked.Decrement(ref count.Active);
                };
            };
        }
        catch (Exception ex) { Log.Info("WebView downloads: " + ex.Message); }
    }

    internal static bool Downloading(CoreWebView2 core) => Downloads.TryGetValue(core, out var c) && Volatile.Read(ref c.Active) > 0;

    void OnSeen(bool seen)
    {
        if (seen)
        {
            _timer.Stop();
            Wake();
            return;
        }
        _unseenSince = DateTime.UtcNow;
        if (Presence.Compatibility) return;
        if (Core(_target()) is { } core)
        {
            TrackDownloads(core);
            try { core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; _lowered = _target(); }
            catch (Exception ex) { Log.Info("WebView low memory: " + ex.Message); }
        }
        _timer.Start();
    }

    /// <summary>The engine of a WebView2 or WebView2CompositionControl (null before it starts, or after it's disposed).</summary>
    static CoreWebView2? Core(FrameworkElement? v)
    {
        try
        {
            return v switch
            {
                WebView2 w => w.CoreWebView2,
                WebView2CompositionControl c => c.CoreWebView2,
                _ => null,
            };
        }
        catch (Exception) { return null; }
    }

    async Task TrySleepAsync()
    {
        if (_trying || _watch.IsSeen || _asleep is not null) return;
        var view = _target();
        if (Core(view) is not { } core || view is null) return;
        bool audio = false;
        try { audio = core.IsDocumentPlayingAudio; } catch (Exception) { }
        bool busy = false;
        try { busy = _busy?.Invoke() == true; } catch (Exception) { }
        // 3.18 review: never while the user is in it — its window active, or the page holding keyboard focus (a form being
        // edited): hiding the view would drop that focus.
        try { busy |= Window.GetWindow(view) is { IsActive: true } || view.IsKeyboardFocusWithin; } catch (Exception) { }
        var rest = WebViewSleepPolicy.Decide(false, DateTime.UtcNow - _unseenSince, audio, Downloading(core), busy, Presence.Compatibility, WebViewSleepPolicy.CurrentSuspendAfter);
        if (rest != WebViewSleepPolicy.Rest.Suspend)
        {
            if (rest == WebViewSleepPolicy.Rest.Low) _timer.Start(); // look again later (audio may stop, the download finish)
            return;
        }
        _trying = true;
        bool hid = false;
        try
        {
            // TrySuspendAsync needs the controller invisible: the WPF control passes its IsVisible on to it.
            // (Remember whether the page was its window's focused element, so waking gives the focus back.)
            _hadFocus = HasLogicalFocus(view);
            if (view.Visibility == Visibility.Visible) { view.Visibility = Visibility.Hidden; hid = true; }
            bool ok = await core.TrySuspendAsync();
            if (ok && !_watch.IsSeen)
            {
                _asleep = view;
                _hidIt = hid;
                return;
            }
            if (ok) { try { core.Resume(); } catch (Exception) { } }
            if (hid && view.Visibility == Visibility.Hidden && !KeepHidden()) view.Visibility = Visibility.Visible;
            RestoreFocus(view);
            if (!_watch.IsSeen) _timer.Start();
        }
        catch (Exception ex)
        {
            Log.Info("WebView suspend: " + ex.Message);
            if (hid && view.Visibility == Visibility.Hidden && !KeepHidden()) view.Visibility = Visibility.Visible;
            RestoreFocus(view);
        }
        finally { _trying = false; }
    }

    void Wake()
    {
        var view = _asleep;
        bool hid = _hidIt;
        _asleep = null;
        _hidIt = false;
        if (view is not null)
        {
            if (hid && view.Visibility == Visibility.Hidden && !KeepHidden()) view.Visibility = Visibility.Visible;
            if (Core(view) is { } core)
                try { if (core.IsSuspended) core.Resume(); } catch (Exception ex) { Log.Info("WebView resume: " + ex.Message); }
            RestoreFocus(view);
        }
        var lowered = _lowered ?? view;
        _lowered = null;
        if (Core(lowered) is { } c)
            try { c.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch (Exception ex) { Log.Info("WebView normal memory: " + ex.Message); }
    }

    static bool HasLogicalFocus(FrameworkElement view)
    {
        try
        {
            if (view.IsKeyboardFocusWithin) return true;
            return Window.GetWindow(view) is { } w && System.Windows.Input.FocusManager.GetFocusedElement(w) is DependencyObject d
                   && (ReferenceEquals(d, view) || view.IsAncestorOf(d));
        }
        catch (Exception) { return false; }
    }

    /// <summary>Gives the keyboard focus back to a view that had it before it was hidden (once it's visible again).</summary>
    void RestoreFocus(FrameworkElement view)
    {
        if (!_hadFocus) return;
        _hadFocus = false;
        try
        {
            view.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                try
                {
                    if (view.IsVisible && !view.IsKeyboardFocusWithin && Window.GetWindow(view) is { } w
                        && (System.Windows.Input.FocusManager.GetFocusedElement(w) is null || ReferenceEquals(System.Windows.Input.FocusManager.GetFocusedElement(w), view)))
                        view.Focus();
                }
                catch (Exception) { }
            });
        }
        catch (Exception) { }
    }

    /// <summary>The host is about to change or close the view: wake it first (shown, resumed, Normal).</summary>
    public void WakeNow() { _timer.Stop(); Wake(); }
}
