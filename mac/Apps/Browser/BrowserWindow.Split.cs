using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>Two tabs side by side. The pair shows while one of its tabs is in front; a click in the other page brings that one to the front (bar, search and shortcuts are for it).</summary>
public sealed partial class BrowserWindow
{
    Tab? _left, _right; double _cut = 0.5; readonly Grid _halves = new() { IsVisible = false }; readonly Border _divider = new() { Width = 10, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeWestEast) }; const double HalfHead = 40, HalfGap = 10, HalfLeast = 240;
    bool Paired => _left is not null && _right is not null && _tabs.Contains(_left) && _tabs.Contains(_right);
    bool Both => Paired && !_gridOpen && (_cur == _left || _cur == _right); internal bool SideBySide => Both;
    /// <summary>The tab beside the one in front, while both show.</summary>
    Tab? Other => !Both ? null : _cur == _left ? _right : _left; internal Tab? Beside => Other;

    void BuildSplit(Grid area)
    {
        area.Children.Insert(1, _halves); AutomationProperties.SetName(_divider, "Divider between the pages"); Touch.SetDrags(_divider, true); ToolTip.SetTip(_divider, "Drag to change the widths; double-click for equal halves"); double? from = null; area.SizeChanged += (_, _) => { if (Both) PlaceHalves(); };
        _divider.PointerPressed += (_, e) => { e.Handled = true; if (e.ClickCount == 2) { _cut = 0.5; PlaceHalves(); return; } from = LeftWidth - e.GetPosition(_halves).X; e.Pointer.Capture(_divider); }; _divider.PointerMoved += (_, e) => { if (from is not { } f || _pages.Bounds.Width < 1) return; _cut = Math.Clamp((f + e.GetPosition(_halves).X) / (_pages.Bounds.Width - HalfGap), 0.1, 0.9); PlaceHalves(); }; _divider.PointerReleased += (_, _) => from = null; _divider.PointerCaptureLost += (_, _) => from = null;
    }
    double LeftWidth { get { double all = Math.Max(0, _pages.Bounds.Width - HalfGap), least = Math.Min(HalfLeast, all / 2); return Math.Round(Math.Clamp(all * _cut, least, all - least)); } }

    /// <summary>Called whenever what shows may have changed: panels, start page and headings get their places.</summary>
    void ShowHalves()
    {
        if (!Paired) _left = _right = null; bool both = Both; _halves.IsVisible = both; if (!both) { _halves.Children.Clear(); _over.Margin = default; foreach (var c in _pages.Children) c.Margin = default; return; }
        var o = Other!; if (o.Pane is null && o.Reader is null && o.Url.Length > 0 && o.Problem is null) Wake(o); foreach (var c in _pages.Children) if (c == o.Reader || c == o.Pane && o.Reader is null) c.IsVisible = o.Problem is null && o.Url.Length > 0; FillHalves(); PlaceHalves();
    }
    void PlaceHalves()
    {
        if (!Both) return; double l = LeftWidth, all = _pages.Bounds.Width; Thickness Of(Tab t, double top) => t == _left ? new(0, top, Math.Max(0, all - l), 0) : new(l + HalfGap, top, 0, 0);
        foreach (var t in new[] { _left!, _right! }) { if (t.Pane is { } p) p.Margin = Of(t, HalfHead); if (t.Reader is { } r) r.Margin = Of(t, HalfHead); } _over.Margin = Of(_cur!, HalfHead); _divider.Margin = new Thickness(l, 0, 0, 0); foreach (var c in _halves.Children.OfType<Border>()) if (c.Tag is (Tab t, double top)) c.Margin = Of(t, top);
    }
    void FillHalves()
    {
        if (!Both) return; foreach (var c in _halves.Children.Where(c => c != _divider).ToList()) _halves.Children.Remove(c); int n = 0; foreach (var t in new[] { _left!, _right! })
        {
            bool on = t == _cur; var o = t == _left ? _right! : _left!; var row = new DockPanel { Margin = new Thickness(10, 0, 2, 0) }; Control icon = t.Icon is { } b ? Picture(b, 16) : Ui.Icon(t.Private ? "sf:eyeglasses" : t.Url.Length == 0 ? "sf:star" : Glyph.Globe, 13, P.SubText); icon.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
            var x = Small(Glyph.Close, $"Show only “{Names.Clean(o.Name, 40)}”", () => { Unpair(); Activate(o); ShowPage(); }); x.SetForeground(P.SubText); DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); if (t == _right) { var s = Small("sf:arrow.left.arrow.right", "Swap sides", Swap); s.SetForeground(P.SubText); DockPanel.SetDock(s, Dock.Right); row.Children.Add(s); } row.Children.Add(Ui.Text(t.Name, 12.5, on ? P.Text : P.SubText, on ? FontWeight.SemiBold : FontWeight.Normal));
            var head = new Border { Height = HalfHead, VerticalAlignment = VerticalAlignment.Top, Background = P.Bar, BorderBrush = on ? P.AccentInk : P.Line, BorderThickness = new Thickness(0, 0, 0, on ? 2 : 1), Child = row, Tag = (t, 0.0) }; AutomationProperties.SetName(head, (t == _left ? "Left page: " : "Right page: ") + t.Name); AutomationProperties.SetItemStatus(head, on ? "Selected" : ""); head.PointerPressed += (_, e) => { if (!e.Handled) { e.Handled = true; Activate(t); } }; _halves.Children.Insert(n++, head);
            if (on || t.Problem is null && t.Url.Length > 0) continue; var w = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) }; w.Children.Add(Ui.Icon(t.Problem?.Icon ?? "sf:star", 30, P.SubText)); var say = Ui.Text(t.Problem?.Title ?? "New tab", 15, P.Text, FontWeight.SemiBold, wrap: true); say.TextAlignment = TextAlignment.Center; say.Margin = new Thickness(0, 10, 0, 4); w.Children.Add(say); var hint = Ui.Text(t.Problem is null ? "Click here, then type an address." : "Click here to see what can be done.", 13, P.SubText, wrap: true); hint.TextAlignment = TextAlignment.Center; w.Children.Add(hint); var fill = new Border { Child = w, Background = P.Card, Cursor = Cursors.Hand, Tag = (t, HalfHead) }; AutomationProperties.SetName(fill, "Use the other page"); fill.PointerPressed += (_, e) => { e.Handled = true; Activate(t); }; _halves.Children.Insert(n++, fill);
        }
        if (!_halves.Children.Contains(_divider)) _halves.Children.Add(_divider);
    }

    internal void ShowBeside(Tab other) { if (_cur is not { } c || other == c || !_tabs.Contains(other)) return; if (!Paired || _left != c && _right != c) { _left = c; _right = other; } else if (_left == c) _right = other; else _left = other; ShowGrid(false); ShowPage(); StripChanged(); PlanRest(); Session.Save(); }
    void Unpair() { if (_left is null && _right is null) return; _left = _right = null; StripChanged(); PlanRest(); Session.Save(); }
    void Swap() { (_left, _right) = (_right, _left); _cut = 1 - _cut; ShowPage(); Session.Save(); }
    /// <summary>A link beside the page it's on; an empty tab when nothing is given.</summary>
    void OpenBeside(string? url) { if (_cur is not { } c) return; var n = NewTab(null, false, c.Private, c); if (n.Pane is null && n.Url.Length > 0 && url is not null) n.Url = ""; ShowBeside(n); if (url is not null) Load(n, url, c.Committed); else { Activate(n); Edit(); } }
    void SplitMenu(Control? at)
    {
        var l = new List<MenuItemSpec>(); if (Both) { var c = _cur!; l.Add(new("sf:rectangle", "Show one page", () => { Unpair(); ShowPage(); })); l.Add(new("sf:arrow.left.arrow.right", "Swap sides", Swap)); l.Add(new("-", "-", null)); } l.Add(new(Glyph.Add, "A new tab", () => OpenBeside(null))); foreach (var t in _tabs.Where(t => t != _cur && t != Other && (t.Private == _cur?.Private)).OrderByDescending(t => t.LastUsed).Take(12)) l.Add(new(t.Private ? "sf:eyeglasses" : Glyph.Globe, Names.Clean(t.Name, 50), () => ShowBeside(t))); ShowMenu(l, at, Both ? "Side by side" : "Show beside this page");
    }
    int HalfOf(Tab t) => !Paired || Windows.Count > 0 && Windows[0] != this ? 0 : t == _left ? 1 : t == _right ? 2 : 0;
}
