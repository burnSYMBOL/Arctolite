using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Arctolite.UI;

/// <summary>
/// Sideways-scrolling strips (chips, tabs, picture rows…) that work with every kind of input:
/// <list type="bullet">
/// <item>touch: panning sideways (and an up/down drag that starts on the strip scrolls the list around it);
/// a tap on a chip still works, a pan never "clicks" the chip it started on;</item>
/// <item>a precision touchpad's two-finger sideways swipe and a tilting wheel (WM_MOUSEHWHEEL, which WPF ignores:
/// one hook per window scrolls whatever is under the pointer);</item>
/// <item>the ordinary wheel over a strip that only scrolls sideways, and Shift+wheel anywhere.</item>
/// </list>
/// </summary>
public static class HorizontalScroll
{
    const int WM_MOUSEHWHEEL = 0x020E;
    /// <summary>How far (px) a finger moves before a strip counts as panned (and its chip press is called off).</summary>
    const double PanSlop = 8;

    sealed class State
    {
        public bool Panned;
        public DateTime PannedAt;
    }

    static readonly ConditionalWeakTable<ScrollViewer, State> Strips = new();
    static readonly ConditionalWeakTable<HwndSource, object> Hooked = new();

    /// <summary>Makes <paramref name="sv"/> scroll sideways with touch, touchpad, wheel and Shift+wheel. Safe to call twice.</summary>
    public static ScrollViewer Enable(ScrollViewer sv)
    {
        if (Strips.TryGetValue(sv, out _)) return sv;
        var st = new State();
        Strips.Add(sv, st);
        // Both: sideways panning moves the strip; the up/down part is handed to the list around it (below).
        if (sv.PanningMode is PanningMode.None or PanningMode.HorizontalOnly or PanningMode.HorizontalFirst) sv.PanningMode = PanningMode.Both;
        sv.ManipulationBoundaryFeedback += (_, e) => e.Handled = true; // no window shake at the ends
        sv.AddHandler(UIElement.ManipulationStartingEvent, new EventHandler<ManipulationStartingEventArgs>((_, _) => st.Panned = false), true);
        sv.AddHandler(UIElement.ManipulationDeltaEvent, new EventHandler<ManipulationDeltaEventArgs>((_, e) => OnDelta(sv, st, e)), true);
        // The lift after a pan isn't a tap on the chip under the finger.
        sv.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!st.Panned || e.StylusDevice is null) return;
            st.Panned = false;
            if (DateTime.UtcNow - st.PannedAt < TimeSpan.FromSeconds(3)) e.Handled = true;
        }), true);
        sv.PreviewMouseWheel += (_, e) => OnWheel(sv, e);
        if (sv.IsLoaded) HookWindowOf(sv);
        sv.Loaded += (_, _) => HookWindowOf(sv);
        return sv;
    }

    /// <summary>A strip of its own: a horizontal ScrollViewer around <paramref name="content"/>, already enabled.</summary>
    public static ScrollViewer Strip(UIElement content) => Enable(new ScrollViewer
    {
        Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        PanningMode = PanningMode.Both, Focusable = false,
    });

    static void OnDelta(ScrollViewer sv, State st, ManipulationDeltaEventArgs e)
    {
        var total = e.CumulativeManipulation.Translation;
        if (!st.Panned && (Math.Abs(total.X) > PanSlop || Math.Abs(total.Y) > PanSlop))
        {
            st.Panned = true;
            st.PannedAt = DateTime.UtcNow;
            // A chip that took the press lets go, so lifting the finger doesn't press it.
            if (Mouse.Captured is DependencyObject c && c != sv && IsInside(c, sv)) Mouse.Capture(null);
        }
        // The up/down part of the drag scrolls the list this strip sits in (the chat, a sheet), inertia included.
        double dy = e.DeltaManipulation.Translation.Y;
        if (Math.Abs(dy) > 0.01 && sv.ScrollableHeight <= 0.5 && OuterVertical(sv) is { } outer)
            outer.ScrollToVerticalOffset(outer.VerticalOffset - dy);
    }

    static void OnWheel(ScrollViewer sv, MouseWheelEventArgs e)
    {
        if (e.Handled || (Keyboard.Modifiers & ModifierKeys.Control) != 0) return; // Ctrl+wheel is zoom, not scrolling
        var outer = OuterVertical(sv);
        // PreviewMouseWheel tunnels: a list inside this area that scrolls up and down (a column in Files' column view)
        // hasn't seen the turn yet, and it's that list's.
        bool inner = InnerVertical(e.OriginalSource as DependencyObject, sv);
        var d = WheelScroll.Vertical(e.Delta, (Keyboard.Modifiers & ModifierKeys.Shift) != 0, sv.HorizontalOffset, sv.ScrollableWidth, sv.ScrollableHeight, outer is not null, inner);
        switch (d.Action)
        {
            case WheelAction.Sideways:
                sv.ScrollToHorizontalOffset(d.Offset);
                e.Handled = true;
                break;
            case WheelAction.Outer when outer is not null:
                outer.ScrollToVerticalOffset(outer.VerticalOffset - e.Delta);
                e.Handled = true;
                break;
            case WheelAction.Default when sv.ScrollableHeight <= 0.5 && outer is not null:
                // A sideways-only strip at its end: the wheel goes on to the list (a ScrollViewer would swallow it).
                outer.ScrollToVerticalOffset(outer.VerticalOffset - e.Delta);
                e.Handled = true;
                break;
        }
    }

    /// <summary>The nearest ScrollViewer around <paramref name="sv"/> that scrolls up and down.</summary>
    static ScrollViewer? OuterVertical(ScrollViewer sv)
    {
        for (var d = Parent(sv); d is not null; d = Parent(d))
            if (d is ScrollViewer o && o.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled && o.ScrollableHeight > 0.5) return o;
        return null;
    }

    /// <summary>Whether <paramref name="from"/> sits in a ScrollViewer inside <paramref name="sv"/> that can scroll up and down.</summary>
    static bool InnerVertical(DependencyObject? from, ScrollViewer sv)
    {
        for (var d = from; d is not null && d != sv; d = Parent(d))
            if (d is ScrollViewer o && o.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled && o.ScrollableHeight > 0.5) return true;
        return false;
    }

    static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    static bool IsInside(DependencyObject d, DependencyObject ancestor)
    {
        for (var x = d; x is not null; x = Parent(x)) if (x == ancestor) return true;
        return false;
    }

    // ───────── WM_MOUSEHWHEEL ─────────

    /// <summary>
    /// Sideways touchpad swipes (and wheel tilts) scroll whatever sideways-scrolling area is under the pointer in this
    /// window. <see cref="Enable"/> does this for a strip's window by itself; call it for windows without strips.
    /// </summary>
    public static void HookWindow(Window w)
    {
        if (PresentationSource.FromVisual(w) is HwndSource hs) Hook(hs);
        else w.SourceInitialized += (_, _) => { if (PresentationSource.FromVisual(w) is HwndSource s) Hook(s); };
    }

    static void HookWindowOf(Visual v)
    {
        if (PresentationSource.FromVisual(v) is HwndSource hs) Hook(hs);
    }

    static void Hook(HwndSource hs)
    {
        if (hs.IsDisposed || Hooked.TryGetValue(hs, out _)) return;
        Hooked.Add(hs, new object());
        hs.AddHook(WndProc);
    }

    static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEHWHEEL) return IntPtr.Zero;
        try
        {
            int delta = WheelScroll.DeltaFromWParam(wParam.ToInt64());
            var (x, y) = WheelScroll.PointFromLParam(lParam.ToInt64());
            if (HwndSource.FromHwnd(hwnd) is not { RootVisual: UIElement root }) return IntPtr.Zero;
            DependencyObject? hit = null;
            try { hit = root.InputHitTest(root.PointFromScreen(new Point(x, y))) as DependencyObject; } catch (InvalidOperationException) { }
            hit ??= Mouse.DirectlyOver as DependencyObject;
            for (var d = hit; d is not null; d = Parent(d))
            {
                if (d is not ScrollViewer sv || sv.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled) continue;
                if (WheelScroll.Horizontal(delta, sv.HorizontalOffset, sv.ScrollableWidth) is not { } target) continue;
                sv.ScrollToHorizontalOffset(target);
                handled = true;
                break;
            }
        }
        catch (Exception ex) { Arctolite.Services.Log.Info("Sideways scroll: " + ex.Message); }
        return IntPtr.Zero;
    }
}
