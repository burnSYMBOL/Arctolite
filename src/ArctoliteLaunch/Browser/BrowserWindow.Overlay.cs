using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20.1: menus and sheets over the live page, with no black flash.
/// <para>
/// Nothing WPF draws inside the browser window can cover a web view (it's a child window: the "airspace" rule), so up
/// to 3.20 every menu and sheet first swapped the page for a screenshot (<c>Freeze</c>): CapturePreviewAsync, decode
/// the PNG, show the picture, hide the web view. That flashed black: hiding the web view's window uncovers that part of
/// the browser window at once, but WPF only presents the frame with the picture on its next render pass, so for a frame
/// (or more) the area showed the never-painted surface under the child window — black. And the right-click menu gave
/// the capture only 0.7 s before hiding the page anyway, so a slow capture (a big page, a text selection being
/// re-rendered) showed the bare dark window background until the picture arrived.
/// </para>
/// <para>
/// Now the menu layer, the sheets and their messages live in a borderless see-through window owned by the browser
/// window and laid exactly over it. An owned top-level window is always above its owner, child windows included, so the
/// page never has to be hidden. It's the 3.17 DWM-composited see-through path (<see cref="CompositedWindow"/>; the
/// 3.16.3 layered path under Compatibility rendering or when DWM can't), shown only while a menu or sheet is open. If
/// the window can't be made, the old screenshot path is used (and it now keeps the page showing until the picture is
/// on screen).
/// </para>
/// </summary>
public sealed partial class BrowserWindow
{
    BrowserOverlayWindow? _overlay;
    readonly ToastHost _overlayToast = new();
    /// <summary>The overlay couldn't be made: menus use the 3.20 screenshot path.</summary>
    bool _overlayFailed;
    /// <summary>The overlay is up (the browser keeps its full-screen place above the taskbar while it has the focus).</summary>
    bool _overlayShown;
    bool _overlayHooked;

    /// <summary>The window's menu or sheet has the focus (the browser is still the window in front).</summary>
    bool OverlayActive => _overlay is { IsActive: true };

    /// <summary>Where messages go while a menu or sheet is open: over them, in the overlay when it's in use.</summary>
    ToastHost MenuToastHost => _overlay is not null && _overlayShown ? _overlayToast : _toastHost;

    /// <summary>The browser window is closing: its overlay may close with it (otherwise closing the overlay closes the browser).</summary>
    bool _overlayOwnerClosing;

    /// <summary>
    /// Makes sure menus and sheets are in the overlay and it's up (or comes up when the window is restored). False when
    /// the overlay can't be used (the caller takes the screenshot path).
    /// </summary>
    bool UseOverlay()
    {
        if (_overlayFailed) return false;
        if (!EnsureOverlay()) return false;
        ShowOverlay();
        // The menus live in the overlay now: never the screenshot path, even if it couldn't show this moment (minimized).
        return _overlay is not null;
    }

    bool EnsureOverlay()
    {
        if (_overlay is not null) return true;
        if (_overlayFailed) return false;
        if (_src is null || !IsLoaded) return false; // an owner must have been shown first
        BrowserOverlayWindow? o = null;
        try
        {
            o = new BrowserOverlayWindow(this);
            // Its handle now (never shown yet): if DWM couldn't make it see-through it would cover the page in black.
            new System.Windows.Interop.WindowInteropHelper(o).EnsureHandle();
            if (o.Path == TransparencyPath.Composited && CompositedWindow.Failed) throw new InvalidOperationException("DWM composition failed for the overlay");
            // Move the menu layer and the sheets into it (same order: menus under sheets under messages).
            foreach (var layer in new UIElement[] { _menu, Sheets })
            {
                _root.Children.Remove(layer);
                Grid.SetRow(layer, 0);
                Grid.SetRowSpan(layer, 1);
                o.Root.Children.Add(layer);
            }
            _overlayToast.Surface = Theme.Surface;
            o.Root.Children.Add(_overlayToast);
            _overlay = o;
            if (!_overlayHooked)
            {
                _overlayHooked = true;
                var vis = DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement));
                vis.AddValueChanged(_menu, OnOverlayLayerChanged);
                vis.AddValueChanged(Sheets, OnOverlayLayerChanged);
                LocationChanged += (_, _) => SyncOverlay();
                SizeChanged += (_, _) => SyncOverlay();
                _root.SizeChanged += (_, _) => SyncOverlay(); // maximized/full screen margins move the content without resizing the window
                DpiChanged += (_, _) => Dispatcher.BeginInvoke(SyncOverlay, System.Windows.Threading.DispatcherPriority.Loaded);
                StateChanged += (_, _) =>
                {
                    SyncOverlay();
                    // Restored with a menu or sheet still open: Windows brings owned windows back, but make sure.
                    if (WindowState != WindowState.Minimized && _overlay is not null && (_menu.Visibility == Visibility.Visible || Sheets.Visibility == Visibility.Visible)) ShowOverlay();
                };
                // Back to this window (taskbar, Alt+Tab) while a menu or sheet is open: the keyboard goes to it, over the taskbar again in full screen.
                Activated += (_, _) =>
                {
                    if (!_overlayShown || _overlay is not { IsVisible: true }) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        try
                        {
                            if (!_overlayShown || _overlay is not { IsVisible: true } ov || !IsActive) return;
                            if (Mouse.LeftButton == MouseButtonState.Pressed) return; // dragging or resizing the window by its edge: leave it be
                            if ((_mode == "full" || _htmlFull) && !Topmost) Topmost = true;
                            ov.Topmost = Topmost;
                            ov.Activate();
                        }
                        catch (Exception ex) { Log.Info("Browser overlay focus: " + ex.Message); }
                    }, System.Windows.Threading.DispatcherPriority.Input);
                };
                Closing += (_, e) => { if (!e.Cancel) _overlayOwnerClosing = true; };
                Closed += (_, _) => { _overlayOwnerClosing = true; try { _overlay?.Close(); } catch { } _overlay = null; };
            }
            o.PreviewKeyDown += OnOverlayKey;
            o.Deactivated += (_, _) => Dispatcher.BeginInvoke(OnOverlayDeactivated, System.Windows.Threading.DispatcherPriority.Input);
            // Alt+F4 (or anything else) closing the overlay closes the browser window instead; the menus never end up in a closed window.
            o.Closing += (_, e) =>
            {
                if (_overlayOwnerClosing) return;
                e.Cancel = true;
                Dispatcher.BeginInvoke(() => { try { if (!_overlayOwnerClosing && IsLoaded) Close(); } catch { } });
            };
            o.Closed += (_, _) => { if (!_overlayOwnerClosing && _overlay == o) RetireOverlay("it was closed"); };
            SyncOverlay();
            Log.Note("Browser menus: in their own see-through window (no page screenshot)");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Browser menus: the overlay window failed; using the page picture instead", ex);
            if (o is not null && _overlay is null) _overlay = o;
            RetireOverlay(null);
            return false;
        }
    }

    /// <summary>The overlay can't be used (any more): the menus and sheets go back into the window and the screenshot path takes over.</summary>
    void RetireOverlay(string? why)
    {
        if (why is not null) Log.Note("Browser menus: overlay gone (" + why + "); using the page picture instead");
        _overlayFailed = true;
        _overlayShown = false;
        var o = _overlay;
        _overlay = null;
        foreach (var layer in new UIElement[] { _menu, Sheets })
        {
            try
            {
                if (VisualTreeHelper.GetParent(layer) is Panel p && p != _root) p.Children.Remove(layer);
                else if (layer is FrameworkElement { Parent: Panel lp } && lp != _root) lp.Children.Remove(layer);
                if (!_root.Children.Contains(layer))
                {
                    Grid.SetRow(layer, 0);
                    Grid.SetRowSpan(layer, Math.Max(1, _root.RowDefinitions.Count));
                    int at = _root.Children.IndexOf(_toastHost);
                    _root.Children.Insert(at < 0 ? _root.Children.Count : at, layer);
                }
            }
            catch (Exception ex) { Log.Info("Browser overlay: " + ex.Message); }
        }
        try { o?.Root.Children.Remove(_overlayToast); } catch { }
        if (o is not null && !_overlayOwnerClosing)
        {
            _overlayOwnerClosing = true; // its own Closing mustn't close the browser
            try { o.Close(); } catch { }
            _overlayOwnerClosing = false;
        }
        // A menu or sheet was showing in it: it now needs the page picture behind it.
        if (IsLoaded && (_menu.Visibility == Visibility.Visible || Sheets.Visibility == Visibility.Visible)) _ = Freeze();
    }

    /// <summary>The overlay covers the window's client area exactly (and is laid out at that size even while hidden).</summary>
    void SyncOverlay()
    {
        var o = _overlay;
        if (o is null) return;
        try
        {
            if (PresentationSource.FromVisual(this) is not { CompositionTarget: { } ct }) return;
            var tl = ct.TransformFromDevice.Transform(_root.PointToScreen(new Point(0, 0)));
            double w = Math.Max(1, _root.ActualWidth), h = Math.Max(1, _root.ActualHeight);
            o.Left = tl.X;
            o.Top = tl.Y;
            o.Width = w;
            o.Height = h;
            if (!o.IsVisible)
            {
                // Sheets and menus measure against their host: give it the right size before it's shown.
                o.Root.Measure(new Size(w, h));
                o.Root.Arrange(new Rect(0, 0, w, h));
            }
        }
        catch (Exception ex) { Log.Info("Browser overlay position: " + ex.Message); }
    }

    void ShowOverlay()
    {
        var o = _overlay;
        if (o is null) return;
        if (WindowState == WindowState.Minimized) return;
        SyncOverlay();
        if (o.IsVisible) { _overlayShown = true; return; }
        try
        {
            _overlayShown = true; // before it takes the focus: the browser keeps its place above the taskbar
            o.Topmost = Topmost;
            o.Show();
            SyncOverlay(); // again, at the window's own DPI
            o.UpdateLayout();
        }
        catch (Exception ex)
        {
            _overlayShown = false;
            Log.Info("Browser overlay: " + ex.Message);
            RetireOverlay("it couldn't be shown");
        }
    }

    /// <summary>A layer's visibility changed: the overlay comes up for a menu or sheet and goes once both have faded away.</summary>
    void OnOverlayLayerChanged(object? sender, EventArgs e)
    {
        if (_overlay is null) return;
        if (_menu.Visibility == Visibility.Visible || Sheets.Visibility == Visibility.Visible) ShowOverlay();
        else HideOverlay();
    }

    void HideOverlay()
    {
        var o = _overlay;
        if (o is null || !_overlayShown && !o.IsVisible) return;
        if (_menu.Visibility == Visibility.Visible || Sheets.Visibility == Visibility.Visible) return;
        bool hadFocus = o.IsActive;
        _overlayShown = false;
        try { o.Hide(); } catch (Exception ex) { Log.Info("Browser overlay: " + ex.Message); }
        if (hadFocus && IsVisible && WindowState != WindowState.Minimized)
        {
            try { Activate(); } catch { }
            // Nothing in the window took the keyboard (a menu item didn't start typing an address): back to the page.
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (!IsActive || _editing || _overlayShown) return;
                    if (Keyboard.FocusedElement is Visual f && f != this && IsAncestorOf(f)) return;
                    _cur?.View.Focus();
                }
                catch { }
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    /// <summary>Escape closes the menu, then the top sheet; the browser's own keys don't reach the page underneath.</summary>
    void OnOverlayKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Escape) return;
        if (_menu.IsOpen) { _menu.Close(); e.Handled = true; }
        else if (Sheets.IsOpen) { Sheets.CancelTop(); e.Handled = true; }
    }

    /// <summary>Another app came in front: a menu closes (like any menu); sheets stay. Full screen gives up its place above the taskbar.</summary>
    void OnOverlayDeactivated()
    {
        if (_overlay is null || _overlay.IsActive || IsActive) return;
        if (_menu.IsOpen) _menu.Close();
        if (Topmost && (_mode == "full" || _htmlFull)) Topmost = false;
        if (_overlay.Topmost) _overlay.Topmost = false;
    }

    /// <summary>The 3.20 path's last step (overlay unavailable): waits until the page's picture is on screen, so hiding the page never shows black.</summary>
    static async Task PictureOnScreen()
    {
        var tcs = new TaskCompletionSource();
        int frames = 0;
        EventHandler? h = null;
        h = (_, _) =>
        {
            // Two frames: the picture has been rendered and presented before the web view's window is hidden.
            if (++frames < 2) return;
            tcs.TrySetResult();
        };
        CompositionTarget.Rendering += h;
        try { await Task.WhenAny(tcs.Task, Task.Delay(250)); }
        finally { CompositionTarget.Rendering -= h; }
    }
}

/// <summary>
/// The browser's menu and sheet layer as its own see-through window over the browser window (3.20.1; see
/// <see cref="BrowserWindow"/>.Overlay). Borderless, not in the taskbar, owned (so always above the page), DWM-composited.
/// </summary>
sealed class BrowserOverlayWindow : Window
{
    public readonly Grid Root = new();
    /// <summary>DWM-composited or layered (3.16.3) see-through path.</summary>
    public readonly TransparencyPath Path;

    public BrowserOverlayWindow(Window owner)
    {
        Path = CompositedWindow.Setup(this, "browser menus");
        Title = "Arctolite Browser";
        ShowInTaskbar = false;
        ShowActivated = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        FontFamily = Theme.UiFont;
        // Not fully clear: on the layered (3.16.3) path a click on alpha 0 would go through to the page instead of closing the menu.
        Root.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Content = Root;
        Owner = owner;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        if (owner.Icon is { } icon) Icon = icon;
        // Never in Alt+Tab or Task view on its own (owned already keeps it out; a tool window makes sure).
        SourceInitialized += (_, _) =>
        {
            try
            {
                var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
            }
            catch { }
        };
    }

    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}
