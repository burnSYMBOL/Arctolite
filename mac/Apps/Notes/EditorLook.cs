namespace Arctolite.UI.Apps.Notes;

/// <summary>The editor control's own styles and template (Mail's writing box uses them too).</summary>
static partial class EditorLook
{
    static bool _there;
    public static void Ensure() { if (_there && Application.Current!.Styles.OfType<Avalonia.Markup.Xaml.Styling.StyleInclude>().Any(s => s.Source?.Host == "avaloniaedit")) return; _there = true; Application.Current!.Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://AvaloniaEdit/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") }); }
    /// <summary>(The control's own method does nothing in this version.)</summary>
    public static void ScrollToY(this AvaloniaEdit.TextEditor e, double y) { if (e.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } v) v.Offset = new Vector(v.Offset.X, Math.Clamp(y, 0, Math.Max(0, v.Extent.Height - v.Viewport.Height))); }
    /// <summary>The control's own template asks for the whole text with every key (for its placeholder, which isn't used here): 200 MB for a 100 MB file.</summary>
    public static readonly Avalonia.Controls.Templates.FuncControlTemplate<AvaloniaEdit.Editing.TextArea> Template = new((e, names) =>
    {
        var left = new ItemsControl { Focusable = false, ItemsSource = e.LeftMargins, ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal }) }; DockPanel.SetDock(left, Dock.Left);
        var text = new Avalonia.Controls.Presenters.ContentPresenter { Name = "PART_CP", Focusable = false, Cursor = new Cursor(StandardCursorType.Ibeam), Background = Brushes.Transparent }; names.Register("PART_CP", text); var d = new DockPanel { Focusable = false }; d.Children.Add(left); d.Children.Add(text); return d;
    });
}
