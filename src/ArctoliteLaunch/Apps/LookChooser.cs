using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Arctolite.UI.Apps;

/// <summary>
/// Every appearance chooser: Light, Dark and OLED black as chips. While the look matches Windows (the default), the
/// chip for whichever of Light or Dark Windows is set to is highlighted (live) and a small "Matches Windows" note
/// shows; after picking a look, a "Match Windows" button goes back to following Windows.
/// </summary>
public sealed class LookChooser : StackPanel
{
    readonly ChoiceChips _chips;
    readonly TextBlock _note;
    readonly GlassButton _match;
    AppLook _look;

    /// <summary>The user picked a look: Light, Dark, OLED black, or Auto ("Match Windows").</summary>
    public event Action<AppLook>? Chosen;

    public AppLook Look => _look;

    public LookChooser(AppLook current, Brush? sub = null)
    {
        _look = Looks.Normalize(current);
        _chips = new ChoiceChips(Looks.Names, Looks.IndexOf(_look));
        AutomationProperties.SetName(_chips, "Appearance");
        _chips.SelectionChanged += i => Pick(Looks.At(i));
        Children.Add(_chips);

        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        _note = Ui.Text(Looks.MatchesWindows, 13, sub ?? Theme.SubText);
        _note.VerticalAlignment = VerticalAlignment.Center;
        _note.Margin = new Thickness(2, 6, 0, 6);
        _match = new GlassButton(null, Looks.MatchWindows) { Margin = new Thickness(0, 4, 8, 4) };
        AutomationProperties.SetHelpText(_match, "Go back to Light or Dark following Windows' setting");
        _match.Click += () => Pick(AppLook.Auto);
        row.Children.Add(_note);
        row.Children.Add(_match);
        Children.Add(row);
        Update();

        Loaded += (_, _) => { SystemTheme.Hook(); SystemTheme.Changed -= Update; SystemTheme.Changed += Update; Update(); };
        Unloaded += (_, _) => SystemTheme.Changed -= Update;
    }

    void Pick(AppLook look)
    {
        _look = Looks.Normalize(look);
        Update();
        Chosen?.Invoke(_look);
    }

    void Update()
    {
        bool auto = Looks.FollowsWindows(_look);
        _chips.Select(Looks.IndexOf(_look), raise: false);
        _note.Visibility = auto ? Visibility.Visible : Visibility.Collapsed;
        _match.Visibility = auto ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>The same choice as menu items (for apps whose look is picked from a menu).</summary>
public static class LookMenus
{
    /// <summary>
    /// Light, Dark and OLED black (a check on the look in effect), then "Match Windows" (checked, with "Matches
    /// Windows" as its hint, while <paramref name="current"/> follows Windows).
    /// </summary>
    public static List<MenuItemSpec> Items(AppLook current, Action<AppLook> choose, string prefix = "")
    {
        var effective = Looks.Resolve(current);
        bool auto = Looks.FollowsWindows(current);
        var items = Looks.Order.Select(l => new MenuItemSpec(l == effective ? Glyph.Check : "", prefix + Looks.Name(l), () => choose(l))).ToList();
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(auto ? Glyph.Check : "", prefix + Looks.MatchWindows, () => choose(AppLook.Auto),
            Hint: auto ? Looks.MatchesWindows : "Light or dark, following Windows"));
        return items;
    }
}
