using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Showing only what has certain colour tags in the open folder, with a bar that says so and clears it.</summary>
public sealed partial class FilePane
{
    int _tagFilter;
    Border? _tagBar;
    WrapPanel? _tagBarDots;

    /// <summary>The tag bits the folder is filtered by (0 = everything).</summary>
    public int TagFilter => _tagFilter;

    public void SetTagFilter(int mask, bool render = true)
    {
        _tagFilter = mask & 0x7F;
        if (_tagBar is not null)
        {
            _tagBar.Visibility = _tagFilter == 0 ? Visibility.Collapsed : Visibility.Visible;
            _tagBarDots!.Children.Clear();
            foreach (var t in FileTags.Tags(_tagFilter))
                _tagBarDots.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = FileTags.Brush(t), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        if (render && !IsHome) { _limit = 300; Render(null); }
    }

    Border BuildTagBar()
    {
        var row = new DockPanel();
        var clear = new GlassButton(Glyph.Close, "Show everything") { MinHeight = 46 };
        clear.Click += () => SetTagFilter(0);
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(clear);
        var label = Ui.Text("Only items tagged", 14, Theme.Text);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(6, 0, 10, 0);
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        _tagBarDots = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_tagBarDots);
        _tagBar = new Border { Child = row, Margin = new Thickness(10, 0, 10, 10), Padding = new Thickness(8), CornerRadius = new CornerRadius(16), Background = Theme.GlassFill, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_tagBar, "Tag filter");
        return _tagBar;
    }
}
