namespace Arctolite.UI;

/// <summary>An entry in the menu bar ("-" is a line), with the key that does the same.</summary>
public sealed record BarItem(string Text, Action? Act = null, Key Key = Key.None, KeyModifiers Mods = KeyModifiers.Meta);

/// <summary>
/// An app's menu bar and its ⌘ keys from one list. The window hands its keys to <see cref="Handle"/>; macOS may give the
/// same key press to the menu bar as well, so an entry runs only once per press.
/// </summary>
public sealed class MenuBar(Func<bool>? busy = null)
{
    readonly List<(string Title, BarItem[] Items)> _menus = new(); BarItem? _last; long _at; bool _fromBar;
    public MenuBar Add(string title, params BarItem[] items) { _menus.Add((title, items)); return this; }
    /// <summary>For the checks: every entry.</summary>
    internal IEnumerable<BarItem> Items => _menus.SelectMany(m => m.Items);
    void Run(BarItem i, bool bar) { long now = Environment.TickCount64; if (_last == i && bar != _fromBar && now - _at < 200) return; _last = i; _at = now; _fromBar = bar; if (busy?.Invoke() != true) i.Act?.Invoke(); }
    /// <summary>Does what the key stands for; false when no entry has it (or a sheet is in front).</summary>
    public bool Handle(KeyEventArgs e)
    {
        if (e.Handled || busy?.Invoke() == true) return false; if (Items.FirstOrDefault(i => i.Key != Key.None && i.Key == e.Key && i.Mods == e.KeyModifiers) is not { } hit) return false; e.Handled = true; Run(hit, false); return true;
    }
    /// <summary>Puts the entries in macOS' menu bar (only in a real window).</summary>
    public void Fill(NativeMenu bar)
    {
        foreach (var (title, items) in _menus)
        {
            var m = new NativeMenu(); foreach (var i in items) { if (i.Text == "-") { m.Items.Add(new NativeMenuItemSeparator()); continue; } var n = new NativeMenuItem(i.Text); if (i.Key != Key.None) n.Gesture = new KeyGesture(i.Key, i.Mods); n.Click += (_, _) => Run(i, true); m.Items.Add(n); }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m });
        }
    }
}
