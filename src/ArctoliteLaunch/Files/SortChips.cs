using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Arctolite.Core.Files;
using Arctolite.Core.Settings;

namespace Arctolite.UI;

/// <summary>
/// Sort chips for a folder view — Name, Date modified, Type, Size. Tap one to sort by it (newest / largest first for
/// dates and sizes), tap the chosen one again to flip the direction; the arrow on it shows which way. The choice lives
/// in <see cref="FilesSettings"/>, so it's remembered and shared with Arctolite Files.
/// </summary>
public sealed class SortChips : StackPanel
{
    readonly FilesSettings _fs;
    readonly List<(FilesSort Sort, GlassButton Button)> _chips = new();

    /// <summary>Raised after a tap changed the sort (save and reload then).</summary>
    public event Action? Changed;

    public SortChips(FilesSettings fs, double height = 44)
    {
        _fs = fs;
        Orientation = Orientation.Horizontal;
        AutomationProperties.SetName(this, "Sort by");
        var label = Ui.Text("Sort", 14, Theme.SubText, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(2, 0, 10, 0);
        Children.Add(label);
        foreach (var s in FileSortChoice.All)
        {
            var sort = s;
            var b = new GlassButton(null, FileSortChoice.Label(s)) { MinHeight = height, Height = height, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 0, 14, 0) };
            b.Click += () =>
            {
                FileSortChoice.Tap(_fs, sort);
                Refresh();
                Changed?.Invoke();
            };
            _chips.Add((s, b));
            Children.Add(b);
        }
        Refresh();
    }

    /// <summary>Shows the current choice (call after it was changed elsewhere, e.g. the Files sort menu).</summary>
    public void Refresh()
    {
        foreach (var (s, b) in _chips)
        {
            bool on = _fs.Sort == s;
            b.SetAccent(on);
            b.Text = on ? FileSortChoice.Label(s) + (_fs.SortDescending ? "  ↓" : "  ↑") : FileSortChoice.Label(s);
            var dir = FileSortChoice.Direction(s, on ? _fs.SortDescending : FileSortChoice.StartsDescending(s));
            AutomationProperties.SetName(b, "Sort by " + FileSortChoice.Label(s));
            AutomationProperties.SetItemStatus(b, on ? "Selected, " + dir : "");
            b.ToolTip = on ? FileSortChoice.Label(s) + ": " + dir + " (tap to flip)" : "Sort by " + FileSortChoice.Label(s).ToLowerInvariant();
        }
    }
}
