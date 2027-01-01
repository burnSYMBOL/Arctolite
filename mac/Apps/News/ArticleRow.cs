using Arctolite.Core.Apps.News;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.News;

/// <summary>One story in the list: a magazine card or a compact row. Click opens it, right-click has the rest; read and "read later" buttons show under the pointer.</summary>
sealed class ArticleRow : Border
{
    readonly NewsWindow _w; readonly CardSize _size;
    readonly TextBlock _title, _star, _later; readonly Border _dot; readonly StackPanel _quick;
    readonly CancellationTokenSource _gone = new();
    /// <summary>Shows which story the keys act on.</summary>
    readonly Border _ring = new() { BorderThickness = new Thickness(2.5), IsHitTestVisible = false, IsVisible = false };
    public bool Chosen { get => _ring.IsVisible; set { _ring.BorderBrush = _w.P.AccentInk; _ring.IsVisible = value; } }
    public Article Article { get; }
    public int Index { get; }

    /// <summary>How tall a story is in the list at this size (all the same, so thousands scroll smoothly).</summary>
    public static double HeightOf(CardSize s)
    {
        double meta = Skin.Fs(13) * 1.5, title = Skin.Fs(s.TitleSize) * 1.32, text = Skin.Fs(s.PreviewSize) * 1.42;
        return s.List ? Math.Ceiling(20 + meta + 4 + title * 2 + 2 + text) : Math.Ceiling(12 + s.ImageHeight + 28 + meta + 12 + title * Math.Min(3, s.TitleLines) + text * s.PreviewLines);
    }

    public ArticleRow(NewsWindow w, Article a, int index, CardSize size)
    {
        _w = w; Article = a; Index = index; _size = size; var p = w.P;
        _title = Ui.Text(a.Title, size.TitleSize, p.Text, FontWeight.SemiBold, wrap: true); _title.TextTrimming = TextTrimming.CharacterEllipsis; _title.LineHeight = Skin.Fs(size.TitleSize) * 1.32; _title.MaxLines = size.List ? 2 : 3; _title.VerticalAlignment = VerticalAlignment.Top;
        _dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = NewsWindow.Unread, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _star = Ui.Icon(Glyph.StarFill, 12, NewsWindow.Gold); _star.Margin = new Thickness(6, 0, 0, 0);
        _later = Ui.Icon("sf:bookmark.fill", 12, NewsWindow.Orange); _later.Margin = new Thickness(6, 0, 0, 0);

        var meta = new DockPanel { Height = Math.Ceiling(Skin.Fs(13) * 1.5) };
        DockPanel.SetDock(_dot, Dock.Left); meta.Children.Add(_dot);
        var when = new StackPanel { Orientation = Orientation.Horizontal }; when.Children.Add(Ui.Text("  ·  " + NewsApp.Ago(a.Published), 13, p.SubText)); when.Children.Add(_star); when.Children.Add(_later);
        DockPanel.SetDock(when, Dock.Right);
        var line = new Grid { HorizontalAlignment = HorizontalAlignment.Left }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(Ui.Text(w.FeedName(a), 13, p.SubText, FontWeight.SemiBold)); Grid.SetColumn(when, 1); line.Children.Add(when); meta.Children.Add(line);

        var preview = Ui.Text(a.Preview, size.PreviewSize, p.SubText, wrap: true); preview.TextTrimming = TextTrimming.CharacterEllipsis; preview.LineHeight = Skin.Fs(size.PreviewSize) * 1.42; preview.VerticalAlignment = VerticalAlignment.Top;

        // Title and text share what's left, so a story without a picture simply shows more of its text.
        var text = new Grid(); text.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); text.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); text.RowDefinitions.Add(new RowDefinition());
        text.Children.Add(meta); _title.Margin = size.List ? new Thickness(0, 4, 0, 2) : new Thickness(0, 6, 0, 6); Grid.SetRow(_title, 1); text.Children.Add(_title); Grid.SetRow(preview, 2); text.Children.Add(preview);

        _quick = new StackPanel { Orientation = Orientation.Horizontal, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0) };
        var body = new Grid();
        if (size.List)
        {
            var g = new Grid { Margin = new Thickness(14, 10, 14, 9) }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.Children.Add(text);
            if (a.Image is not null) { var frame = Frame(p, 72); frame.Width = 72; frame.CornerRadius = new CornerRadius(10); frame.Margin = new Thickness(12, 0, 0, 0); frame.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(frame, 1); g.Children.Add(frame); Load(frame, 200); }
            body.Children.Add(g); body.Children.Add(new Border { Height = 1, Background = p.Line, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 0) });
            CornerRadius = new CornerRadius(12); Background = Brushes.Transparent;
        }
        else
        {
            var stack = new DockPanel(); if (a.Image is not null) { var frame = Frame(p, size.ImageHeight); DockPanel.SetDock(frame, Dock.Top); stack.Children.Add(frame); Load(frame, size.MinWidth >= 440 ? 1600 : 900); }
            text.Margin = new Thickness(16, 12, 16, 14); stack.Children.Add(text); body.Children.Add(stack);
            Margin = new Thickness(6); CornerRadius = new CornerRadius(16); Background = p.Card;
        }
        body.Children.Add(_quick); body.Children.Add(_ring); _ring.CornerRadius = CornerRadius; Child = body; ClipToBounds = true;
        Kit.Pressable(this, () => _w.OpenFromList(Article), () => _w.ArticleMenu(Article, null)); Cursor = Cursors.Hand; AutomationProperties.SetName(this, a.Title);
        var rest = Background; PointerEntered += (_, _) => { Background = p.CardHover; Quick(); }; PointerExited += (_, _) => { Background = rest; _quick.IsVisible = false; };
        DetachedFromVisualTree += (_, _) => { _gone.Cancel(); _w.Left(this); };
        Update();
    }

    static Border Frame(AppPalette p, double height) => new() { Height = height, Background = p.IsLight ? new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)) : p.CardHover, ClipToBounds = true };

    /// <summary>The buttons under the pointer: on Windows these are swipes.</summary>
    void Quick()
    {
        _quick.Children.Clear();
        void B(string glyph, string name, Action act) { var b = new GlassButton(glyph, glyphSize: 13) { Width = 32, Height = 30, MinWidth = 32, MinHeight = 30, CornerRadius = new CornerRadius(9), Margin = new Thickness(4, 0, 0, 0) }; b.SetRest(Skin.GlassStrong); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += () => { act(); if (_quick.IsVisible) Quick(); }; _quick.Children.Add(b); }
        B(Article.Read ? "sf:circle.fill" : "sf:checkmark", Article.Read ? "Mark as unread" : "Mark as read", () => _w.ToggleRead(Article));
        B(Article.Starred ? "sf:star.fill" : "sf:star", Article.Starred ? "Remove star" : "Star", () => _w.ToggleStar(Article));
        B(Article.ReadLater ? "sf:bookmark.fill" : "sf:bookmark", Article.ReadLater ? "Remove from Read later" : "Read later", () => _w.ToggleLater(Article));
        _quick.IsVisible = true;
    }

    async void Load(Border frame, int px)
    {
        var img = new Image { Stretch = Stretch.UniformToFill }; RenderOptions2.HighQuality(img); frame.Child = img;
        if (RemoteImages.Ready(Article.Image!, px) is { } now) { img.Source = now; return; }
        try { await Task.Delay(90, _gone.Token); } catch (OperationCanceledException) { return; } // scrolled past: don't ask for it
        var bmp = await RemoteImages.Load(Article.Image!, px, _gone.Token);
        if (_gone.IsCancellationRequested) return;
        if (bmp is null || bmp.PixelSize.Width < 40) { frame.IsVisible = false; return; }
        img.Source = bmp; img.Opacity = 0; Anim.Fade(img, 1, 200);
    }

    public void Update()
    {
        var p = _w.P;
        _dot.IsVisible = !Article.Read;
        _title.Foreground = Article.Read ? p.SubText : p.Text;
        _title.FontWeight = Article.Read ? FontWeight.Normal : FontWeight.SemiBold;
        _star.IsVisible = Article.Starred;
        _later.IsVisible = Article.ReadLater;
        AutomationProperties.SetItemStatus(this, (Article.Read ? "Read" : "Unread") + (Article.Starred ? ", starred" : "") + (Article.ReadLater ? ", read later" : ""));
    }
}
