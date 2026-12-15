using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Arctolite.UI;

public sealed record MenuItemSpec(string Glyph, string Text, Action? Action, bool Enabled = true, bool Danger = false, string? Hint = null);

/// <summary>Touch-friendly glass context menu that pops from the pressed icon.</summary>
public sealed class ContextMenuLayer : Grid
{
    readonly Rectangle _catcher = new() { Fill = Brushes.Transparent };
    Border? _menu;

    public bool IsOpen => _menu is not null;
    /// <summary>The open menu's panel (the interactive tutorial keeps its bubble clear of it).</summary>
    public FrameworkElement? Panel => _menu;
    public event Action? Closed;
    /// <summary>The panel's fill instead of the launcher's liquid glass (app windows: a solid surface, no wallpaper sampling).</summary>
    public Brush? Surface { get; set; }

    static void UseSurface(Border b, Brush? surface)
    {
        if (surface is null) return;
        b.Background = surface;
        if (b is GlassPanel g) g.SampleBackdrop = false;
    }

    public ContextMenuLayer()
    {
        Visibility = Visibility.Collapsed;
        Children.Add(_catcher);
        _catcher.MouseDown += (_, e) => { e.Handled = true; Close(); };
        _catcher.TouchDown += (_, e) => { e.Handled = true; Close(); };
    }

    double HostW => (Parent as FrameworkElement)?.ActualWidth is > 0 and var w ? w : ActualWidth;
    double HostH => (Parent as FrameworkElement)?.ActualHeight is > 0 and var h ? h : ActualHeight;

    public void Show(string? title, IReadOnlyList<MenuItemSpec> items, Rect anchor)
    {
        Close(animate: false);
        var panel = new StackPanel { Margin = new Thickness(6) };
        if (title is not null)
        {
            var t = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold);
            t.Margin = new Thickness(14, 8, 14, 6);
            panel.Children.Add(t);
        }
        GlassButton? first = null;
        foreach (var it in items)
        {
            if (it.Text == "-")
            {
                panel.Children.Add(new Rectangle { Height = 1, Fill = Theme.GlassStroke, Margin = new Thickness(10, 4, 10, 4) });
                continue;
            }
            var row = new MenuRow(it);
            row.Click += () =>
            {
                if (!it.Enabled) return;
                Close();
                it.Action?.Invoke();
            };
            first ??= it.Enabled ? row : null;
            panel.Children.Add(row);
        }
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, MaxHeight = Math.Max(200, HostH - 40) };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        _menu = Ui.Glass(20);
        UseSurface(_menu, Surface);
        _menu.Child = scroll;
        // Touch-sized, but never wider than the window (it always opens fully on screen).
        _menu.Width = Math.Min(320 * Math.Max(1, Theme.FontScale * 0.9), Math.Max(200, HostW - 32));
        _menu.HorizontalAlignment = HorizontalAlignment.Left;
        _menu.VerticalAlignment = VerticalAlignment.Top;
        _menu.RenderTransformOrigin = new Point(0.5, 0);
        var scale = new ScaleTransform(0.92, 0.92);
        _menu.RenderTransform = scale;
        AutomationProperties.SetName(_menu, title ?? "Menu");
        Children.Add(_menu);
        Visibility = Visibility.Visible;
        _menu.Measure(new Size(_menu.Width, double.PositiveInfinity));
        double h = Math.Min(_menu.DesiredSize.Height, Math.Max(200, HostH - 40));
        if (anchor.IsEmpty) anchor = new Rect(HostW / 2, HostH / 3, 1, 1);
        double x = Math.Clamp(anchor.X + anchor.Width / 2 - _menu.Width / 2, 16, Math.Max(16, HostW - _menu.Width - 16));
        double y = anchor.Bottom + 8;
        if (y + h > HostH - 16)
        {
            y = anchor.Top - h - 8;
            _menu.RenderTransformOrigin = new Point(0.5, 1);
        }
        y = Math.Clamp(y, 16, Math.Max(16, HostH - h - 16));
        _menu.Margin = new Thickness(x, y, 0, 0);
        _menu.Opacity = 0;
        Anim.Fade(_menu, 1, 140);
        Anim.Scale(scale, 1, 260, Anim.Spring);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => first?.Focus());
    }

    public void Close(bool animate = true)
    {
        var m = _menu;
        if (m is null) return;
        _menu = null;
        if (animate) Anim.Fade(m, 0, 110, () => { Children.Remove(m); if (_menu is null) Visibility = Visibility.Collapsed; });
        else { Children.Remove(m); Visibility = Visibility.Collapsed; }
        Closed?.Invoke();
    }

    sealed class MenuRow : GlassButton
    {
        public MenuRow(MenuItemSpec it) : base(null, null, false, it.Danger)
        {
            Background = Brushes.Transparent;
            BorderThickness = new Thickness(0);
            CornerRadius = new CornerRadius(12);
            Padding = new Thickness(12, 4, 12, 4);
            MinHeight = Math.Max(52, Theme.MinTarget); // a comfortable finger target
            HorizontalAlignment = HorizontalAlignment.Stretch;
            var fg = it.Danger ? Theme.Danger : Theme.Text;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = Ui.Icon(it.Glyph, 18, fg);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.VerticalAlignment = VerticalAlignment.Center;
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var main = Ui.Text(it.Text, 16, fg);
            main.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(main);
            if (it.Hint is not null)
            {
                var hint = Ui.Text(it.Hint, 13, Theme.SubText);
                hint.TextWrapping = TextWrapping.Wrap;
                hint.Margin = new Thickness(0, 1, 0, 0);
                stack.Children.Add(hint);
            }
            Grid.SetColumn(stack, 1);
            g.Children.Add(icon);
            g.Children.Add(stack);
            Child = g;
            IsEnabled = it.Enabled;
            AutomationProperties.SetName(this, it.Text + (it.Hint is null ? "" : ". " + it.Hint));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key is Key.Down or Key.Up)
            {
                e.Handled = true;
                MoveFocus(new TraversalRequest(e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                return;
            }
            base.OnKeyDown(e);
        }
    }
}

/// <summary>Hosts modal glass sheets (dialogs, pickers, editors) inside the launcher — no separate Windows windows.</summary>
public sealed class SheetHost : Grid
{
    readonly Rectangle _dim = new() { Fill = Theme.Dim };
    readonly Stack<(Border card, Action cancel)> _stack = new();
    readonly Dictionary<Border, SoftShadow> _shadows = new();

    public bool IsOpen => _stack.Count > 0;
    /// <summary>The sheet on top (the interactive tutorial points into it and keeps its bubble clear of it).</summary>
    public FrameworkElement? TopCard => _stack.Count > 0 ? _stack.Peek().card : null;
    /// <summary>The panel's fill instead of the launcher's liquid glass (app windows: a solid surface, no wallpaper sampling).</summary>
    public Brush? Surface { get; set; }

    static void UseSurface(Border b, Brush? surface)
    {
        if (surface is null) return;
        b.Background = surface;
        if (b is GlassPanel g) g.SampleBackdrop = false;
    }
    /// <summary>Raised when the last open sheet closes.</summary>
    public event Action? AllClosed;

    public SheetHost()
    {
        Visibility = Visibility.Collapsed;
        Children.Add(_dim);
        _dim.MouseDown += (_, e) => { e.Handled = true; CancelTop(); };
        _dim.TouchDown += (_, e) => { e.Handled = true; CancelTop(); };
    }

    /// <summary>Shows a sheet. <paramref name="build"/> receives a completion callback and returns the sheet content. A NaN <paramref name="width"/> sizes the sheet to its content.</summary>
    public Task<T?> Show<T>(Func<Action<T?>, FrameworkElement> build, double width = 560, bool dismissable = true)
    {
        // 3.21.1: whoever awaits the answer carries on after the tap that gave it has finished, never inside its
        // click handler: a second sheet, a save and a page rebuild from inside a touch's input handling could make
        // WPF end the process (Orbit's "Change its action" did it often).
        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Border? card = null;
        void Complete(T? value)
        {
            if (card is null || tcs.Task.IsCompleted) return;
            Remove(card);
            tcs.TrySetResult(value);
        }
        var content = build(Complete);
        card = Ui.Glass(28);
        UseSurface(card, Surface);
        card.Padding = new Thickness(28, 24, 28, 24);
        double hostW = (Parent as FrameworkElement)?.ActualWidth ?? ActualWidth, hostH = (Parent as FrameworkElement)?.ActualHeight ?? ActualHeight;
        if (double.IsNaN(width))
        {
            // Sized to its content (up to the host): compact sheets such as "Send to".
            card.MaxWidth = Math.Max(320, hostW - 40);
            card.MinWidth = Math.Min(300, card.MaxWidth);
        }
        else card.Width = Math.Min(width * Math.Max(1, Theme.FontScale * 0.85), Math.Max(320, hostW - 40));
        card.MaxHeight = Math.Max(300, hostH - 48);
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.Child = content;
        var scale = new ScaleTransform(0.94, 0.94);
        var slide = new TranslateTransform();
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        card.RenderTransform = new TransformGroup { Children = { scale, slide } };
        card.Opacity = 0;
        // The shadow is drawn behind the card, not as an effect on it: an effect re-renders the whole (often window-sized)
        // card through a blur every time a glow or drawing inside it moves (it made every glow crawl during setup).
        var shadow = SoftShadow.TakeFrom(card, 28);
        if (shadow is not null) { Children.Add(shadow); _shadows[card] = shadow; }
        Children.Add(card);
        if (dismissable) SwipeDownToDismiss(card, slide);
        _stack.Push((card, () => { if (dismissable) Complete(default); }));
        Visibility = Visibility.Visible;
        Anim.Fade(_dim, 1, 180);
        Anim.Fade(card, 1, 160);
        Anim.Scale(scale, 1, 300, Anim.Spring);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => card.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
        return tcs.Task;
    }

    void Remove(Border card)
    {
        var list = _stack.ToList();
        list.RemoveAll(x => x.card == card);
        _stack.Clear();
        foreach (var x in Enumerable.Reverse(list)) _stack.Push(x);
        Anim.Fade(card, 0, 120, () =>
        {
            Children.Remove(card);
            if (_shadows.Remove(card, out var shadow)) Children.Remove(shadow);
        });
        if (_stack.Count == 0) { Anim.Fade(_dim, 0, 160, () => { if (_stack.Count == 0) Visibility = Visibility.Collapsed; }); AllClosed?.Invoke(); }
    }

    /// <summary>
    /// A finger dragging the sheet down moves it along; let go far enough down and it closes (like Cancel). A drag
    /// that starts on something that scrolls up, pans or takes text is left alone.
    /// </summary>
    void SwipeDownToDismiss(Border card, TranslateTransform slide)
    {
        int id = -1;
        Point start = default;
        bool sliding = false, swallowUp = false;
        card.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!swallowUp || e.StylusDevice is null) return;
            swallowUp = false;
            e.Handled = true;
        }), true);
        card.PreviewTouchDown += (_, e) =>
        {
            swallowUp = false;
            if (id >= 0 || !Equals(_stack.Count > 0 ? _stack.Peek().card : null, card)) return;
            if (OwnsDownDrag(e.OriginalSource as DependencyObject, card)) return;
            id = e.TouchDevice.Id;
            start = e.GetTouchPoint(this).Position;
            sliding = false;
        };
        card.PreviewTouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != id) return;
            var p = e.GetTouchPoint(this).Position;
            double dy = p.Y - start.Y, dx = p.X - start.X;
            if (!sliding)
            {
                // A control that took the finger for itself (a GlassSlider, the colour picker's square) keeps it.
                if (e.TouchDevice.Captured is DependencyObject cap && cap != card && cap is not ScrollViewer && card.IsAncestorOf(cap)) { id = -1; return; }
                if (dy < -10 || Math.Abs(dx) > 24 && Math.Abs(dx) > dy) { id = -1; return; } // scrolling up or sideways
                if (dy < 18 || dy < Math.Abs(dx) * 1.5) return;
                sliding = true;
                swallowUp = true;
                // The button the drag started on lets go: lifting the finger mustn't press it.
                if (Mouse.Captured is DependencyObject c && card.IsAncestorOf(c)) Mouse.Capture(null);
            }
            Anim.Set(slide, TranslateTransform.YProperty, Math.Max(0, dy - 18));
        };
        void End(bool cancel)
        {
            if (id < 0) return;
            id = -1;
            if (!sliding) return;
            sliding = false;
            double y = slide.Y;
            if (!cancel && y > Math.Min(140, Math.Max(80, card.ActualHeight * 0.22))) { Anim.To(slide, TranslateTransform.YProperty, y + 80, 140, Anim.EaseOut); CancelTop(); }
            else Anim.To(slide, TranslateTransform.YProperty, 0, 260, Anim.Spring);
        }
        card.PreviewTouchUp += (_, e) => { if (e.TouchDevice.Id == id) End(false); };
        card.LostTouchCapture += (_, e) => { if (e.TouchDevice.Id == id && e.TouchDevice.Captured is null) End(true); };
    }

    /// <summary>Whether a downward drag from <paramref name="d"/> belongs to it (a list scrolled down, a text box, a slider, a zoomable picture).</summary>
    static bool OwnsDownDrag(DependencyObject? d, DependencyObject stop)
    {
        for (; d is not null && d != stop; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            switch (d)
            {
                case ScrollViewer sv when sv.VerticalOffset > 0.5: return true;
                case ScrollViewer: continue;
                case TextBox or PasswordBox or RichTextBox or Slider or GlassSlider or ColorPicker: return true;
                case UIElement u when u.IsManipulationEnabled: return true;
            }
        }
        return false;
    }

    public bool CancelTop()
    {
        if (_stack.Count == 0) return false;
        _stack.Peek().cancel();
        return true;
    }

    // ───────── stock dialogs ─────────

    public static StackPanel Header(string title, string? subtitle = null)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        s.Children.Add(Ui.Text(title, 22, Theme.Text, FontWeights.SemiBold, wrap: true));
        if (subtitle is not null)
        {
            var sub = Ui.Text(subtitle, 14, Theme.SubText, wrap: true);
            sub.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(sub);
        }
        return s;
    }

    public static StackPanel Buttons(params GlassButton[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        foreach (var b in buttons) { b.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(b); }
        return row;
    }

    public async Task<bool> Confirm(string title, string message, string ok = "OK", bool danger = false, string cancel = "Cancel")
    {
        string cancelText = cancel;
        var r = await Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(Header(title, message));
            var cancel = new GlassButton(null, cancelText);
            var go = new GlassButton(null, ok, accent: !danger, danger: danger);
            cancel.Click += () => done(false);
            go.Click += () => done(true);
            s.Children.Add(Buttons(cancel, go));
            return s;
        }, 520);
        return r == true;
    }

    public Task<string?> Prompt(string title, string label, string initial, string ok = "Save", int? selectLength = null)
    {
        return Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(Header(title));
            var box = new GlassTextBox(label, initial, 17);
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) done(box.Text); };
            s.Children.Add(box);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, ok, accent: true);
            cancel.Click += () => done(null);
            go.Click += () => done(box.Text);
            s.Children.Add(Buttons(cancel, go));
            box.Loaded += (_, _) => { box.Box.Focus(); if (selectLength is { } n) box.Box.Select(0, Math.Clamp(n, 0, box.Box.Text.Length)); else box.Box.SelectAll(); };
            return s;
        }, 520);
    }

    public async Task<int> Pick(string title, IReadOnlyList<(string glyph, string text)> options, string? subtitle = null)
    {
        var r = await Show<int?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(Header(title, subtitle));
            var list = new StackPanel();
            for (int i = 0; i < options.Count; i++)
            {
                int idx = i;
                var b = new GlassButton(options[i].glyph, options[i].text) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                b.Click += () => done(idx);
                list.Children.Add(b);
            }
            s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(Buttons(cancel));
            return s;
        }, 480);
        return r ?? -1;
    }

    /// <summary>
    /// Like <see cref="Pick"/> but compact: each option is a button that ends where its text ends, the buttons wrap,
    /// and the sheet is only as wide as it needs to be ("Send to").
    /// </summary>
    public async Task<int> PickCompact(string title, IReadOnlyList<(string glyph, string text)> options, string? subtitle = null)
    {
        double maxW = 460 * Math.Max(1, Theme.FontScale * 0.85);
        var r = await Show<int?>(done =>
        {
            var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var head = Header(title, subtitle);
            head.MaxWidth = maxW;
            head.HorizontalAlignment = HorizontalAlignment.Left;
            s.Children.Add(head);
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = maxW, HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < options.Count; i++)
            {
                int idx = i;
                var b = new GlassButton(string.IsNullOrEmpty(options[i].glyph) ? null : options[i].glyph, options[i].text)
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    HorizontalContentAlignmentLeft = true,
                    Margin = new Thickness(0, 0, 8, 8),
                };
                b.Click += () => done(idx);
                wrap.Children.Add(b);
            }
            s.Children.Add(new ScrollViewer { Content = wrap, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly });
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var row = Buttons(cancel);
            row.Margin = new Thickness(0, 12, 0, 0);
            s.Children.Add(row);
            return s;
        }, double.NaN);
        return r ?? -1;
    }
}

/// <summary>Bottom toast with an optional action ("Undo").</summary>
public sealed class ToastHost : Grid
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    Border? _current;
    /// <summary>The panel's fill instead of the launcher's liquid glass (app windows: a solid surface, no wallpaper sampling).</summary>
    public Brush? Surface { get; set; }

    static void UseSurface(Border b, Brush? surface)
    {
        if (surface is null) return;
        b.Background = surface;
        if (b is GlassPanel g) g.SampleBackdrop = false;
    }

    public ToastHost()
    {
        IsHitTestVisible = true;
        VerticalAlignment = VerticalAlignment.Bottom;
        HorizontalAlignment = HorizontalAlignment.Center;
        Margin = new Thickness(0, 0, 0, 72);
        _timer.Tick += (_, _) => Hide();
    }

    public void Show(string message, string? actionText = null, Action? action = null)
    {
        Hide(immediate: true);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var text = Ui.Text(message, 15);
        text.MaxWidth = 560;
        text.Margin = new Thickness(6, 0, 12, 0);
        row.Children.Add(text);
        if (actionText is not null && action is not null)
        {
            var b = new GlassButton(null, actionText, accent: true) { MinHeight = 40 };
            b.Click += () => { Hide(); action(); };
            row.Children.Add(b);
        }
        var card = Ui.Glass(22);
        UseSurface(card, Surface);
        card.Padding = new Thickness(18, 10, 10, 10);
        card.Child = row;
        card.MinHeight = 56;
        AutomationProperties.SetLiveSetting(card, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(card, message);
        var move = new TranslateTransform(0, 30);
        card.RenderTransform = move;
        card.Opacity = 0;
        Children.Add(card);
        _current = card;
        Anim.Fade(card, 1, 160);
        Anim.To(move, TranslateTransform.YProperty, 0, 320, Anim.Spring);
        Ui.Announce(card, message);
        _timer.Stop();
        _timer.Start();
    }

    public void Hide(bool immediate = false)
    {
        _timer.Stop();
        var c = _current;
        if (c is null) return;
        _current = null;
        if (immediate) Children.Remove(c);
        else Anim.Fade(c, 0, 160, () => Children.Remove(c));
    }
}
