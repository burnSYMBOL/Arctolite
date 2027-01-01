
namespace Arctolite.UI.Whiteboard;

/// <summary>The layers card: a floating list on the right of the board (top layer first), all with visible buttons.</summary>
public sealed partial class WhiteboardWindow
{
    const string LayersGlyph = "sf:square.3.layers.3d", EyeGlyph = "sf:eye", EyeOffGlyph = "sf:eye.slash", LockGlyph = "sf:lock.fill", UnlockGlyph = "sf:lock.open", UpGlyph = "sf:arrow.up", DownGlyph = "sf:arrow.down";

    readonly Border _layersCard = new() { Visibility = Visibility.Collapsed };
    GlassButton? _layersButton;

    void InitLayers()
    {
        _layersCard.CornerRadius = new CornerRadius(20);
        _layersCard.Padding = new Thickness(10);
        _layersCard.BorderThickness = new Thickness(1);
        _layersCard.Width = 320;
        _layersCard.HorizontalAlignment = HorizontalAlignment.Right;
        _layersCard.VerticalAlignment = VerticalAlignment.Top;
        _layersCard.BoxShadow = Ui.Shadow(24, 4, 0x40);
        _chrome.Children.Add(_layersCard);
        _canvas.LayersChanged += () => { if (_layersCard.Visibility == Visibility.Visible) BuildLayers(); };
        _canvas.LayersRequested += () => { if (_layersCard.Visibility != Visibility.Visible) ToggleLayers(); };
        _chrome.SizeChanged += (_, _) => PlaceLayers();
    }

    void ToggleLayers()
    {
        bool show = _layersCard.Visibility != Visibility.Visible;
        if (show && _scenesCard.Visibility == Visibility.Visible) ToggleScenes();
        _layersCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) BuildLayers();
        _layersButton?.SetAccent(show);
        if (!show && _layersButton is not null) { _layersButton.SetRest(Brushes.Transparent); _layersButton.SetForeground(P.Text); }
    }

    void PlaceLayers()
    {
        // (In a narrow window the minimap goes below the zoom buttons instead of over them.)
        double map = _chrome.Bounds.Width is > 0 and < 450 ? 64 : 8, top = _s.ShowMinimap ? map + MinimapView.CardH + 10 : 8;
        _minimap.Margin = new Thickness(0, map, 16, 0);
        _layersCard.Margin = new Thickness(0, top, 16, 0);
        _layersCard.MaxHeight = Math.Max(200, _chrome.ActualHeight - top - 110);
    }

    void BuildLayers()
    {
        PlaceLayers();
        _layersCard.Background = P.Bar;
        _layersCard.BorderBrush = P.Line;
        var root = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(6, 0, 0, 6) };
        var close = IconButton(Glyph.Close, "Close layers", ToggleLayers, 44);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var add = IconButton(Glyph.Add, "Add layer", _canvas.AddLayer, 44);
        DockPanel.SetDock(add, Dock.Right);
        head.Children.Add(add);
        var title = Text("Layers", 17, weight: FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        if (_canvas.HasSelection)
        {
            var hint = Text("Click ⋯ › Move selection here to move what's selected.", 12, sub: true, wrap: true);
            hint.Margin = new Thickness(8, 6, 8, 0);
            DockPanel.SetDock(hint, Dock.Bottom);
            root.Children.Add(hint);
        }

        var list = new StackPanel();
        var active = _canvas.ActiveLayer.Id;
        var layers = _canvas.Layers;
        // Top layer first, like every drawing app.
        for (int i = layers.Count - 1; i >= 0; i--) list.Children.Add(LayerRow(layers[i], i, layers.Count, layers[i].Id == active));
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        _layersCard.Child = root;
    }

    FrameworkElement LayerRow(Core.Apps.Whiteboard.BoardLayerData l, int index, int count, bool isActive)
    {
        var id = l.Id;
        var row = new DockPanel { MinHeight = 52 };
        GlassButton Small(string glyph, string name, Action act)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 16) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(1, 0, 1, 0), BorderThickness = new Thickness(0) };
            b.SetRest(Brushes.Transparent);
            b.SetForeground(isActive ? Skin.OnAccent : P.Text);
            b.ToolTip = name;
            AutomationProperties.SetName(b, name + ": " + l.Name);
            b.Click += act;
            return b;
        }
        var eye = Small(l.Hidden ? EyeOffGlyph : EyeGlyph, l.Hidden ? "Show layer" : "Hide layer", () => _canvas.SetLayerHidden(id, !l.Hidden));
        var lk = Small(l.Locked ? LockGlyph : UnlockGlyph, l.Locked ? "Unlock layer" : "Lock layer", () => _canvas.SetLayerLocked(id, !l.Locked));
        GlassButton? more = null;
        more = Small(Glyph.More, "Layer options", () => ShowMenu(new List<MenuItemSpec>
        {
            new(Glyph.Rename, "Rename…", () => _ = RenameLayer(id, l.Name)),
            new(UpGlyph, "Move up", () => _canvas.MoveLayer(id, +1), index < count - 1),
            new(DownGlyph, "Move down", () => _canvas.MoveLayer(id, -1), index > 0),
            new("", "Move selection here", () => _canvas.MoveSelectionToLayer(id), _canvas.HasSelection),
            new(Glyph.Delete, "Delete layer…", () => _ = DeleteLayer(id, l.Name), count > 1, Danger: true),
        }, more, l.Name));
        DockPanel.SetDock(eye, Dock.Left);
        DockPanel.SetDock(lk, Dock.Left);
        DockPanel.SetDock(more, Dock.Right);
        row.Children.Add(eye);
        row.Children.Add(lk);
        row.Children.Add(more);
        var name = new TextBlock
        {
            Text = l.Name, FontSize = 15, FontFamily = Skin.UiFont, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = isActive ? Skin.OnAccent : P.Text, Opacity = l.Hidden ? 0.55 : 1,
            FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
        };
        row.Children.Add(name);
        var card = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(2), Margin = new Thickness(0, 2, 0, 2), Child = row, Cursor = Cursors.Hand,
            Background = isActive ? Skin.AccentBrush : Brushes.Transparent, Focusable = true,
        };
        AutomationProperties.SetName(card, l.Name + (isActive ? " (drawing here)" : ""));
        card.ToolTip = isActive ? "New ink and notes go on this layer" : "Click to draw on this layer";
        card.OnClick(() => { _canvas.SetActiveLayer(id); });
        card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; _canvas.SetActiveLayer(id); } };
        return card;
    }

    async Task RenameLayer(string id, string name)
    {
        var n = await Sheets.Prompt("Rename layer", "Layer name", name);
        if (!string.IsNullOrWhiteSpace(n)) _canvas.RenameLayer(id, n);
    }

    async Task DeleteLayer(string id, string name)
    {
        int n = _canvas.CountOn(id);
        if (n > 0 && !await Sheets.Confirm($"Delete “{name}”?", $"The {n} thing{(n == 1 ? "" : "s")} on it go too. You can undo this.", "Delete", danger: true)) return;
        _canvas.DeleteLayer(id);
    }

    /// <summary>The selection bar's "Move to layer" list.</summary>
    void MoveToLayerMenu(FrameworkElement? anchor)
    {
        var items = new List<MenuItemSpec>();
        var layers = _canvas.Layers;
        for (int i = layers.Count - 1; i >= 0; i--)
        {
            var l = layers[i];
            items.Add(new MenuItemSpec(l.Locked ? LockGlyph : l.Hidden ? EyeOffGlyph : "", l.Name, () => _canvas.MoveSelectionToLayer(l.Id)));
        }
        items.Add(new MenuItemSpec(Glyph.Add, "New layer", () => { var sel = _canvas.HasSelection; _canvas.AddLayer(); if (sel) _canvas.MoveSelectionToLayer(_canvas.ActiveLayer.Id); }));
        ShowMenu(items, anchor, "Move to layer");
    }
}
