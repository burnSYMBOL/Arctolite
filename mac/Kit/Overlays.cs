namespace Arctolite.UI;

public sealed record MenuItemSpec(string Glyph, string Text, Action? Action, bool Enabled = true, bool Danger = false, string? Hint = null);

/// <summary>A menu popping from a button (or the pointer) inside the window. "-" is a line.</summary>
public sealed class ContextMenuLayer : Grid
{
    Border? _menu; public bool IsOpen => _menu is not null; public Control? Panel => _menu; public event Action? Closed; public IBrush? Surface { get; set; }
    public ContextMenuLayer() { IsVisible = false; Background = Brushes.Transparent; PointerPressed += (_, e) => { if (e.Source == this) { e.Handled = true; Close(); } }; }
    public void Show(string? title, IReadOnlyList<MenuItemSpec> items, Rect anchor)
    {
        Children.Clear(); var list = new StackPanel(); if (title is not null) { var t = Ui.Text(title, 12, Skin.SubText, FontWeight.SemiBold); t.Margin = new Thickness(12, 6, 12, 6); list.Children.Add(t); }
        foreach (var i in items)
        {
            if (i.Text == "-") { list.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke, Margin = new Thickness(8, 5) }); continue; }
            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center }; IBrush fg = i.Danger ? Skin.Danger : Skin.Text; var ic = Ui.Icon(i.Glyph, 14, fg); ic.Width = 22; ic.Margin = new Thickness(0, 0, 9, 0); DockPanel.SetDock(ic, Dock.Left); row.Children.Add(ic); if (i.Hint is { Length: > 0 } h) { var ht = Ui.Text(h, 12, Skin.SubText); ht.Margin = new Thickness(18, 0, 0, 0); DockPanel.SetDock(ht, Dock.Right); row.Children.Add(ht); } row.Children.Add(Ui.Text(i.Text, 14, fg));
            var b = new GlassButton(null) { Child = row, MinHeight = Skin.MinTarget, Padding = new Thickness(10, 0, 12, 0), CornerRadius = new CornerRadius(8), IsEnabled = i.Enabled && i.Action is not null, AccentGlowAllowed = false }; b.SetRest(Brushes.Transparent); AutomationProperties.SetName(b, i.Text); b.Click += () => { Close(false); i.Action?.Invoke(); }; list.Children.Add(b);
        }
        var m = Ui.Glass(14); m.Background = Surface ?? Skin.Surface; m.Padding = new Thickness(5); m.MinWidth = 200; m.MaxWidth = 420; m.HorizontalAlignment = HorizontalAlignment.Left; m.VerticalAlignment = VerticalAlignment.Top; m.Child = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        double W = Math.Max(300, (Parent as Control)?.Bounds.Width ?? 800), H = Math.Max(200, (Parent as Control)?.Bounds.Height ?? 600); m.MaxHeight = H - 24; m.Opacity = 0; IsVisible = true; Children.Add(m); m.Measure(new Size(W, H)); if (list.DesiredSize.Height > m.MaxHeight - 10) { list.Margin = new Thickness(0, 0, 14, 0); m.Measure(new Size(W, H)); } var s = m.DesiredSize; m.Width = Math.Min(420, Math.Ceiling(s.Width) + 1); s = s.WithWidth(m.Width); double x = Math.Clamp(anchor.Width > 2 && anchor.X + s.Width > W - 12 ? anchor.Right - s.Width : anchor.X, 10, Math.Max(10, W - s.Width - 10)), y = anchor.Bottom + 6; if (y + s.Height > H - 10) y = anchor.Y - s.Height - 6 >= 10 ? anchor.Y - s.Height - 6 : Math.Max(10, H - s.Height - 10);
        m.Margin = new Thickness(x, y, 0, 0); _menu = m; Anim.Fade(m, 1, 110);
    }
    public void Close(bool animate = true) { if (_menu is not { } m) return; _menu = null; if (animate) Anim.Fade(m, 0, 90, () => { Children.Remove(m); if (_menu is null) IsVisible = false; }); else { Children.Remove(m); IsVisible = false; } Closed?.Invoke(); }
}

/// <summary>Sheets: a card over the dimmed window. Esc or a click outside cancels.</summary>
public sealed class SheetHost : Grid
{
    readonly Border _dim = new() { Background = Skin.Dim, Opacity = 0 }; readonly List<(Border Card, Action Cancel)> _stack = new();
    public bool IsOpen => _stack.Count > 0; public Control? TopCard => _stack.Count > 0 ? _stack[^1].Card : null; public IBrush? Surface { get; set; } public event Action? AllClosed;
    public SheetHost() { IsVisible = false; Children.Add(_dim); _dim.PointerPressed += (_, e) => { e.Handled = true; CancelTop(); }; }
    public Task<T?> Show<T>(Func<Action<T?>, Control> build, double width = 560, bool dismissable = true)
    {
        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously); Border? card = null;
        void Complete(T? v) { if (card is null || tcs.Task.IsCompleted) return; Remove(card); tcs.TrySetResult(v); }
        var content = build(Complete); card = Ui.Glass(22); card.Background = Surface ?? Skin.Surface; card.Padding = new Thickness(24, 20); double w = (Parent as Control)?.Bounds.Width ?? 900, h = (Parent as Control)?.Bounds.Height ?? 700;
        if (double.IsNaN(width)) card.MaxWidth = Math.Max(320, w - 40); else card.Width = Math.Min(width, Math.Max(320, w - 40)); card.MaxHeight = Math.Max(300, h - 48); card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center; card.Child = content; var move = new TranslateTransform(0, 14); card.RenderTransform = move; card.Opacity = 0;
        TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<ToastHost>().FirstOrDefault()?.Place(true);
        Children.Add(card); _stack.Add((card, () => { if (dismissable) Complete(default); })); IsVisible = true; Anim.Fade(_dim, 1, 150); Anim.Fade(card, 1, 140); Anim.To(move, TranslateTransform.YProperty, 0, 260, Anim.Decelerate); return tcs.Task;
    }
    void Remove(Border card) { _stack.RemoveAll(x => x.Card == card); Anim.Fade(card, 0, 110, () => Children.Remove(card)); if (_stack.Count == 0) { Anim.Fade(_dim, 0, 140, () => { if (_stack.Count == 0) IsVisible = false; }); AllClosed?.Invoke(); } }
    public bool CancelTop() { if (_stack.Count == 0) return false; _stack[^1].Cancel(); return true; }
    public static StackPanel Header(string title, string? subtitle = null) { var s = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; s.Children.Add(Ui.Text(title, 20, Skin.Text, FontWeight.SemiBold, wrap: true)); if (subtitle is not null) { var t = Ui.Text(subtitle, 13, Skin.SubText, wrap: true); t.Margin = new Thickness(0, 5, 0, 0); s.Children.Add(t); } return s; }
    public static StackPanel Buttons(params GlassButton[] buttons) { var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) }; foreach (var b in buttons) { b.Margin = new Thickness(9, 0, 0, 0); r.Children.Add(b); } return r; }
    public async Task<bool> Confirm(string title, string message, string ok = "OK", bool danger = false, string cancel = "Cancel") => await Show<bool?>(done => { var s = new StackPanel(); s.Children.Add(Header(title, message)); var no = new GlassButton(null, cancel); var go = new GlassButton(null, ok, accent: !danger, danger: danger); no.Click += () => done(false); go.Click += () => done(true); s.Children.Add(Buttons(no, go)); return s; }, 460) == true;
    public Task<string?> Prompt(string title, string label, string initial, string ok = "Save", int? selectLength = null) => Show<string?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(Header(title)); var box = new GlassTextBox(label, initial, 15); box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(box.Text); } }; s.Children.Add(box); var no = new GlassButton(null, "Cancel"); var go = new GlassButton(null, ok, accent: true); no.Click += () => done(null); go.Click += () => done(box.Text); s.Children.Add(Buttons(no, go));
        box.Loaded += (_, _) => { box.Box.Focus(); if (selectLength is { } n) { box.Box.SelectionStart = 0; box.Box.SelectionEnd = Math.Clamp(n, 0, box.Text.Length); } else box.Box.SelectAll(); }; return s;
    }, 460);
    public async Task<int> Pick(string title, IReadOnlyList<(string glyph, string text)> options, string? subtitle = null) => await Show<int?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(Header(title, subtitle)); var l = new StackPanel(); for (int i = 0; i < options.Count; i++) { int n = i; var b = new GlassButton(options[i].glyph, options[i].text) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 7) }; b.Click += () => done(n); l.Children.Add(b); }
        s.Children.Add(new ScrollViewer { Content = l, MaxHeight = 430 }); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(Buttons(no)); return s;
    }, 440) ?? -1;
    public Task<int> PickCompact(string title, IReadOnlyList<(string glyph, string text)> options, string? subtitle = null) => Pick(title, options, subtitle);
}

/// <summary>A short message at the bottom, with an optional action ("Undo").</summary>
public sealed class ToastHost : Grid
{
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(5) }; Border? _now; public IBrush? Surface { get; set; }
    /// <summary>The last message shown (for the checks).</summary>
    public string Last { get; private set; } = "";
    public ToastHost() { VerticalAlignment = VerticalAlignment.Bottom; HorizontalAlignment = HorizontalAlignment.Center; Margin = new Thickness(0, 0, 0, 60); _t.Tick += (_, _) => Hide(); }
    public void Show(string message, string? actionText = null, Action? action = null)
    {
        Hide(true); Last = message; bool sheet = TopLevel.GetTopLevel(this) is { } top && top.GetVisualDescendants().OfType<SheetHost>().Any(h => h.IsOpen); Place(sheet);
        var r = new StackPanel { Orientation = Orientation.Horizontal }; var t = Ui.Text(message, 14, wrap: true); t.MaxWidth = 520; t.Margin = new Thickness(4, 0, 10, 0); r.Children.Add(t); if (actionText is not null && action is not null) { var b = new GlassButton(null, actionText, accent: true); b.Click += () => { Hide(); action(); }; r.Children.Add(b); }
        var c = Ui.Glass(18); c.Background = Surface ?? Skin.Surface; c.Padding = new Thickness(16, 9, 10, 9); c.MinHeight = 46; c.Child = r; AutomationProperties.SetLiveSetting(c, AutomationLiveSetting.Polite); AutomationProperties.SetName(c, message); var m = new TranslateTransform(0, 24); c.RenderTransform = m; c.Opacity = 0; Children.Add(c); _now = c; Anim.Fade(c, 1, 150); Anim.To(m, TranslateTransform.YProperty, 0, 280, Anim.Decelerate); _t.Stop(); _t.Start();
    }
    /// <summary>A sheet has its buttons at the bottom: over one, messages are at the top (one that's showing moves up).</summary>
    internal void Place(bool sheet) { if (sheet == (VerticalAlignment == VerticalAlignment.Top)) return; if (sheet) _own = Margin; VerticalAlignment = sheet ? VerticalAlignment.Top : VerticalAlignment.Bottom; Margin = sheet ? new Thickness(0, 14, 0, 0) : _own; }
    /// <summary>Where the window wants its messages (clear of its own buttons), while a sheet has them at the top.</summary>
    Thickness _own;
    public void Hide(bool immediate = false) { _t.Stop(); if (_now is not { } c) return; _now = null; if (immediate) Children.Remove(c); else Anim.Fade(c, 0, 150, () => Children.Remove(c)); }
}
