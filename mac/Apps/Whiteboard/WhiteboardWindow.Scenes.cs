using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.UI.Whiteboard;

/// <summary>Finding words on a board, and presenting it scene by scene.</summary>
public sealed partial class WhiteboardWindow
{
    const string PresentGlyph = "sf:play.rectangle", FindGlyph = "sf:magnifyingglass";

    // ───────── find ─────────

    readonly Border _findBar = new() { Visibility = Visibility.Collapsed }; TextBox? _findBox; TextBlock? _findCount; List<BoardItem> _found = []; int _foundAt = -1;

    void ShowFind()
    {
        if (!_inBoard) { _searchBox?.Box.Focus(); return; }
        if (_findBar.Child is null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal }; var box = new GlassTextBox("Find on this board", "", 14) { Width = 190 }; _findBox = box.Box; AutomationProperties.SetName(_findBox, "Find on this board"); row.Children.Add(box);
            _findCount = Text("", 12, sub: true); _findCount.MinWidth = 54; _findCount.TextAlignment = TextAlignment.Center; _findCount.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(_findCount);
            row.Children.Add(IconButton("sf:chevron.up", "Previous match", () => NextFound(-1))); row.Children.Add(IconButton("sf:chevron.down", "Next match", () => NextFound(1))); row.Children.Add(IconButton(Glyph.Close, "Close find", HideFind));
            box.Box.TextChanged += (_, _) => { _found = _canvas.Find(box.Text); _foundAt = -1; ShowCount(); };
            box.Box.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; NextFound(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); } else if (e.Key == Key.Escape) { e.Handled = true; HideFind(); } }, RoutingStrategies.Tunnel);
            _findBar.Child = row; _findBar.CornerRadius = new CornerRadius(22); _findBar.Padding = new Thickness(8, 4, 4, 4); _findBar.BorderThickness = new Thickness(1); _findBar.HorizontalAlignment = HorizontalAlignment.Center; _findBar.VerticalAlignment = VerticalAlignment.Top; _findBar.BoxShadow = Ui.Shadow(20, 3, 0x40); _chrome.Children.Add(_findBar);
        }
        _findBar.Background = P.Bar; _findBar.BorderBrush = P.Line; _findCount!.Foreground = P.SubText; _findBar.Margin = new Thickness(8, _chrome.Bounds.Width is > 0 and < 860 ? 64 : 8, 8, 0); _findBar.Visibility = Visibility.Visible;
        _found = _canvas.Find(_findBox!.Text ?? ""); _foundAt = -1; ShowCount(); _findBox.Focus(); _findBox.SelectAll();
    }
    void HideFind() { if (_findBar.Visibility != Visibility.Visible) return; _findBar.Visibility = Visibility.Collapsed; _canvas.Focus(); }
    void ShowCount() => _findCount!.Text = string.IsNullOrWhiteSpace(_findBox?.Text) ? "" : _found.Count == 0 ? "Nothing" : _foundAt < 0 ? $"{_found.Count} found" : $"{_foundAt + 1} of {_found.Count}";
    void NextFound(int by)
    {
        // (Things may have changed since the words were typed.)
        _found = _canvas.Find(_findBox!.Text ?? ""); if (_found.Count == 0) { ShowCount(); return; }
        _foundAt = _foundAt < 0 ? by > 0 ? 0 : _found.Count - 1 : (_foundAt + by + _found.Count) % _found.Count; ShowCount(); _canvas.Reveal(_found[_foundAt]);
    }

    // ───────── the list of scenes ─────────

    readonly Border _scenesCard = new() { Visibility = Visibility.Collapsed };

    void InitScenes()
    {
        _scenesCard.CornerRadius = new CornerRadius(20); _scenesCard.Padding = new Thickness(10); _scenesCard.BorderThickness = new Thickness(1); _scenesCard.Width = 320; _scenesCard.HorizontalAlignment = HorizontalAlignment.Right; _scenesCard.VerticalAlignment = VerticalAlignment.Top; _scenesCard.BoxShadow = Ui.Shadow(24, 4, 0x40);
        _chrome.Children.Add(_scenesCard); _canvas.ScenesChanged += () => { if (_scenesCard.Visibility == Visibility.Visible) BuildScenes(); }; _canvas.PresentStep += Step;
        _canvas.LabelRequested += l => _ = LabelConnectors(l.Data.Text);
        Closed += (_, _) => ForgetShared();
    }

    void ToggleScenes()
    {
        bool show = _scenesCard.Visibility != Visibility.Visible; if (show && _layersCard.Visibility == Visibility.Visible) ToggleLayers();
        _scenesCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed; _canvas.ShowScenes = show; if (show) BuildScenes();
    }

    void BuildScenes()
    {
        PlaceLayers(); _scenesCard.Margin = _layersCard.Margin; _scenesCard.MaxHeight = _layersCard.MaxHeight; _scenesCard.Background = P.Bar; _scenesCard.BorderBrush = P.Line;
        var root = new DockPanel(); var head = new DockPanel { Margin = new Thickness(6, 0, 0, 6) }; var close = IconButton(Glyph.Close, "Close scenes", ToggleScenes, 40); DockPanel.SetDock(close, Dock.Right); head.Children.Add(close); var add = IconButton(Glyph.Add, "Add a scene", _canvas.AddScene, 40); DockPanel.SetDock(add, Dock.Right); head.Children.Add(add);
        var title = Text("Scenes", 17, weight: FontWeights.SemiBold); title.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(title); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        var go = new GlassButton(PresentGlyph, "Present", accent: true) { Margin = new Thickness(6, 8, 6, 2), HorizontalAlignment = HorizontalAlignment.Stretch }; go.Click += () => Present(0); DockPanel.SetDock(go, Dock.Bottom); root.Children.Add(go);
        var list = new StackPanel(); var scenes = _canvas.Scenes;
        if (scenes.Count == 0) { var t = Text("A scene is a part of the board that fills the screen when you present. Move to what you want to show, or select it, and click +. Without scenes the whole board is shown.", 13, sub: true, wrap: true); t.Margin = new Thickness(8, 4, 8, 4); list.Children.Add(t); }
        for (int i = 0; i < scenes.Count; i++)
        {
            int n = i; var s = scenes[i]; var row = new DockPanel { MinHeight = 44 }; GlassButton? more = null;
            more = IconButton(Glyph.More, "Options for " + s.Name, () => ShowMenu(new List<MenuItemSpec>
            {
                new(PresentGlyph, "Present from here", () => Present(n)), new(Glyph.Rename, "Rename…", () => _ = RenameScene(s)),
                new("sf:viewfinder", _canvas.HasSelection ? "Show the selection instead" : "Show what's on screen instead", () => Reframe(s.Id)),
                new(UpGlyph, "Move up", () => _canvas.ChangeScenes(l => (l[n - 1], l[n]) = (l[n], l[n - 1])), n > 0), new(DownGlyph, "Move down", () => _canvas.ChangeScenes(l => (l[n + 1], l[n]) = (l[n], l[n + 1])), n < scenes.Count - 1),
                new(Glyph.Delete, "Remove", () => _canvas.ChangeScenes(l => l.RemoveAt(n)), Danger: true),
            }, more, s.Name), 40);
            DockPanel.SetDock(more, Dock.Right); row.Children.Add(more); var name = Text($"{i + 1}.  {s.Name}", 15); name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(10, 0, 4, 0); name.TextTrimming = TextTrimming.CharacterEllipsis; row.Children.Add(name);
            var card = new Border { Child = row, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true, ToolTip = "Go to this scene" }; AutomationProperties.SetName(card, s.Name); void Go() { _canvas.ClearSelection(); _canvas.Show(new Rect(s.X, s.Y, s.W, s.H).Inflate(Math.Max(s.W, s.H) * 0.06), true); }
            card.OnClick(Go); card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Go(); } }; card.PointerEntered += (_, _) => card.Background = P.CardHover; card.PointerExited += (_, _) => card.Background = Brushes.Transparent; list.Children.Add(card);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); _scenesCard.Child = root;
    }

    void Reframe(string id)
    {
        var v = _canvas.ViewWorld; var r = _canvas.HasSelection ? _canvas.SelectionBounds().Inflate(24 / _canvas.Zoom) : new Rect(v.X, v.Y, v.W, v.H);
        _canvas.ChangeScenes(l => { if (l.FirstOrDefault(x => x.Id == id) is { } s) (s.X, s.Y, s.W, s.H) = (r.X, r.Y, r.Width, r.Height); });
    }
    async Task RenameScene(BoardScene s) { if (await Sheets.Prompt("Rename scene", "Name", s.Name) is { } n && !string.IsNullOrWhiteSpace(n)) _canvas.ChangeScenes(l => { if (l.FirstOrDefault(x => x.Id == s.Id) is { } x) x.Name = n.Trim(); }); }

    // ───────── presenting ─────────

    int _scene; bool _wasFull; Border? _stageBar; TextBlock? _stageText; GlassButton? _laserButton;
    internal bool Presenting => _canvas.Presenting;

    // The screen stays on while a board is presented and can be seen; otherwise the Mac may sleep as always.
    static readonly HashSet<WhiteboardWindow> Shows = []; Arctolite.UI.Apps.Music.WindowSight? _sight; internal Arctolite.UI.Apps.Music.WindowSight? Sight => _sight;
    void KeepOn()
    {
        if (_sight is null) { _sight = new(this); _sight.Changed += KeepOn; Closed += (_, _) => { Shows.Remove(this); StayOn(); }; } if (_canvas.Presenting && _sight.Seen) Shows.Add(this); else Shows.Remove(this); StayOn();
        static void StayOn() { var want = Shows.Count > 0 ? Mac.Stay.Awake : Mac.Stay.Nothing; if (Mac.Staying != want) Mac.StayUp(want, "Presenting a whiteboard"); }
    }

    /// <summary>Fills the screen with the board and shows its scenes one after another.</summary>
    internal void Present(int from)
    {
        if (!_inBoard || _canvas.IsEmpty) { Toast("This board is empty"); return; }
        HideFind(); if (_scenesCard.Visibility == Visibility.Visible) ToggleScenes(); if (_layersCard.Visibility == Visibility.Visible) ToggleLayers(); _options.Visibility = Visibility.Collapsed;
        _scene = Math.Clamp(from, 0, Math.Max(0, _canvas.Scenes.Count - 1)); _canvas.Present(true); KeepOn(); _wasFull = IsFullScreen; if (!_wasFull) ToggleFullScreen();
        _chrome.Visibility = Visibility.Collapsed; TopBar.IsVisible = false; Toasts.Margin = new Thickness(0, 0, 0, 84);
        if (_stageBar is null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(IconButton("sf:chevron.left", "Back (←)", () => Step(-1), 40)); _stageText = Ui.Text("", 13, Skin.Text); _stageText.VerticalAlignment = VerticalAlignment.Center; _stageText.Margin = new Thickness(10, 0, 10, 0); row.Children.Add(_stageText); row.Children.Add(IconButton("sf:chevron.right", "Next (→)", () => Step(1), 40));
            row.Children.Add(_laserButton = IconButton("sf:cursorarrow.rays", "Red pointer (L)", ToggleLaser, 40)); row.Children.Add(IconButton(Glyph.Close, "Stop presenting (Esc)", StopPresenting, 40));
            _stageBar = new Border { Child = row, CornerRadius = new CornerRadius(24), Padding = new Thickness(6, 4, 6, 4), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 16) }; _boardView.Children.Add(_stageBar);
        }
        _stageBar.Background = P.Bar; _stageBar.BorderBrush = P.Line; _stageText!.Foreground = P.Text; _stageBar.Visibility = Visibility.Visible;
        // The window grows to the full screen in its own time: the scene is fitted again with it.
        _canvas.SizeChanged += Fit; _canvas.Focus(); ShowScene(false);
    }
    void Fit(object? s, SizeChangedEventArgs e) { if (_canvas.Presenting) ShowScene(false); }

    void ShowScene(bool glide)
    {
        var all = _canvas.Scenes; var area = all.Count == 0 ? _canvas.ContentBounds().Inflate(40) : new Rect(all[_scene].X, all[_scene].Y, all[_scene].W, all[_scene].H);
        _stageText!.Text = all.Count == 0 ? "Whole board" : $"{all[_scene].Name}  ·  {_scene + 1} of {all.Count}"; _canvas.Show(area, glide);
    }
    void Step(int by) { int n = _canvas.Scenes.Count; if (n == 0 || _scene + by < 0) return; if (_scene + by >= n) { Toast("That was the last scene (Esc: stop)"); return; } _scene += by; ShowScene(true); }
    void ToggleLaser() { _canvas.Laser = !_canvas.Laser; _laserButton!.SetAccent(_canvas.Laser); if (!_canvas.Laser) _laserButton.SetRest(Brushes.Transparent); }

    internal void StopPresenting()
    {
        if (!_canvas.Presenting) return; if (_canvas.Laser) ToggleLaser(); _canvas.SizeChanged -= Fit; _canvas.Present(false); KeepOn(); if (!_wasFull && IsFullScreen) ToggleFullScreen();
        _chrome.Visibility = Visibility.Visible; TopBar.IsVisible = true; _stageBar!.Visibility = Visibility.Collapsed; Toasts.Margin = new Thickness(0, 0, 0, 96); PlaceSelectionBar(); UpdateZoom(); _canvas.Focus();
    }

    bool PresentKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: StopPresenting(); break;
            case Key.Right or Key.Down or Key.Space or Key.PageDown or Key.Enter: Step(1); break;
            case Key.Left or Key.Up or Key.PageUp or Key.Back: Step(-1); break;
            case Key.Home: _scene = 0; ShowScene(true); break;
            case Key.End: _scene = Math.Max(0, _canvas.Scenes.Count - 1); ShowScene(true); break;
            case Key.L: ToggleLaser(); break;
            default: return e.KeyModifiers == KeyModifiers.None;
        }
        return true;
    }
}
