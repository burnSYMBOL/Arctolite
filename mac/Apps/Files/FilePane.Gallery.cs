using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>Gallery view: the selected thing big, what there is to say about it beside it, and everything in the folder as a strip below.</summary>
public sealed partial class FilePane
{
    Grid? _gallery; Looker? _big; Border? _beside; string _bigOf = "";

    void Gallery()
    {
        if (_gallery is null || _gallery.Parent != _body || _grid.Parent != _gallery)
        {
            (_grid.Parent as Panel)?.Children.Remove(_grid); (_grid.Parent as Border)?.Child = null; _bigOf = ""; _big = new Looker(_w, live: false); _beside = new Border { Width = 230 }; _gallery = new Grid { RowDefinitions = new("*,128"), ColumnDefinitions = new("*,Auto") };
            var card = new Border { Child = _big, Margin = new(12, 4, 12, 8), CornerRadius = new(12), ClipToBounds = true, Background = Brushes.Transparent }; card.OnRightClick(() => { if (Chosen is [var e, ..]) _w.ItemMenu(this, e); }); AutomationProperties.SetName(card, "Preview"); card.DoubleTapped += (_, e) => { if (Chosen is [var one]) { e.Handled = true; _ = Open(one); } }; _gallery.Children.Add(card); Grid.SetColumn(_beside, 1); _gallery.Children.Add(_beside);
            Grid.SetRow(_grid, 1); Grid.SetColumnSpan(_grid, 2); _gallery.Children.Add(_grid); _gallery.SizeChanged += (_, e) => _beside.IsVisible = e.NewSize.Width > 640; _body.Children.Clear(); _body.Children.Add(_gallery);
        }
        if (Chosen.Count == 0 && _grid.Items.Count > 0) _grid.Select([_grid.Items[0].Path]); else Big();
    }
    void Big()
    {
        if (_big is null || _beside is null || View != FilesView.Gallery) return; var one = Chosen is [.., var x] ? x : null; if (one is null) return; if (_bigOf == one.Path) return; _bigOf = one.Path; var facts = Facts(one, 210, null); _beside.Child = new ScrollViewer { Content = facts }; _ = _big.Show(one, InArchive);
    }
    /// <summary>What there is to say about something: kind, size, dates, tags.</summary>
    StackPanel Facts(Entry one, double width, Control? picture)
    {
        var s = new StackPanel { Width = width, Margin = new(12, 12, 12, 16) }; if (picture is not null) s.Children.Add(picture); var n = Ui.Text(one.Shown, 15, P.Text, FontWeight.SemiBold, wrap: true); n.TextAlignment = TextAlignment.Center; n.Margin = new(0, picture is null ? 0 : 14, 0, 10); s.Children.Add(n);
        void Fact(string a, string b) { var d = new DockPanel { Margin = new(0, 3, 0, 0) }; var l = Ui.Text(a, 12, P.SubText); l.Width = 74; DockPanel.SetDock(l, Dock.Left); d.Children.Add(l); d.Children.Add(Ui.Text(b, 12, P.Text, wrap: true)); s.Children.Add(d); }
        Fact("Kind", one.Type); if (one.Size >= 0) Fact("Size", Words.Size(one.Size)); if (one.Modified != default) Fact("Modified", Words.Date(one.Modified)); if (one.Seen.CreatedNs != 0 && !InArchive) Fact("Created", Words.Date(one.Seen.Created)); if (InTrash) { Fact("Was in", one.From is { } f ? Names.Shown(Spots.Short(Disk.Parent(f))) : "Not noted"); if (one.When is { } w) Fact("Thrown away", Words.Date(w)); } if (one.Tags != 0 || one.Labels.Count > 0) Fact("Tags", FilesWindow.TagsOf(one));
        if (Kinds.Picture(one.Ext) && !InArchive) More(); return s;
        async void More() { var f = await Task.Run(() => Services.Mac.PictureFacts(one.Path)); if (f.TryGetValue("PixelWidth", out var w) && f.TryGetValue("PixelHeight", out var h)) Fact("Pixels", $"{w} × {h}"); if (f.TryGetValue("Model", out var m)) Fact("Camera", m); }
    }
}
