using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>"Thought for 12 s": the model's reasoning, folded away (tap to open), streaming while it thinks.</summary>
internal sealed class ThinkingSection : StackPanel
{
    readonly ChatTurn _turn;
    readonly AppPalette _p;
    readonly GlassButton _head;
    readonly TextBlock _chevron;
    readonly Border _body;
    readonly TextBlock _text;
    readonly ScrollViewer _scroll;
    int _shownLength = -1;

    public ThinkingSection(ChatTurn turn, AppPalette p)
    {
        _turn = turn;
        _p = p;
        Visibility = Visibility.Collapsed;
        Margin = new Thickness(0, 0, 0, 10);
        _head = new GlassButton("", "Thinking…", glyphSize: 13) { MinHeight = 40, Height = 40, Padding = new Thickness(12, 0, 10, 0), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(20) };
        _head.SetRest(p.Card);
        _head.BorderBrush = p.Line;
        _head.SetForeground(p.SubText);
        _chevron = Ui.Icon("", 11, p.SubText);
        _chevron.Margin = new Thickness(8, 0, 0, 0);
        if (_head.Child is Panel content) content.Children.Add(_chevron);
        _head.Click += Toggle;
        Children.Add(_head);
        _text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = Theme.Fs(13.5), Foreground = p.SubText, LineHeight = Theme.Fs(13.5) * 1.5, LineStackingStrategy = LineStackingStrategy.MaxHeight };
        _scroll = new ScrollViewer { Content = _text, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        _scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        _body = new Border
        {
            Child = _scroll, Visibility = Visibility.Collapsed, Margin = new Thickness(8, 8, 0, 0), Padding = new Thickness(14, 4, 4, 4),
            BorderBrush = p.Line, BorderThickness = new Thickness(2, 0, 0, 0),
        };
        Children.Add(_body);
    }

    void Toggle()
    {
        _turn.ThinkingOpen = !_turn.ThinkingOpen;
        _shownLength = -1;
        Update();
        if (_turn.ThinkingOpen) Anim.FadeIn(_body, 160);
    }

    public void Update()
    {
        bool any = _turn.Thinking.Length > 0;
        Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (!any) return;
        bool thinking = _turn.Streaming && _turn.ThinkingSeconds is null;
        var label = thinking ? "Thinking…" : _turn.ThinkingSeconds is double s ? "Thought for " + ChatRules.Duration(s) : "Thoughts";
        if (_head.Text != label) _head.Text = label;
        _chevron.Text = _turn.ThinkingOpen ? "" : "";
        AutomationProperties.SetName(_head, label + (_turn.ThinkingOpen ? ", shown" : ", hidden"));
        _head.ToolTip = _turn.ThinkingOpen ? "Hide the model's reasoning" : "Show the model's reasoning";
        _body.Visibility = _turn.ThinkingOpen ? Visibility.Visible : Visibility.Collapsed;
        if (_turn.ThinkingOpen && _turn.Thinking.Length != _shownLength)
        {
            bool atEnd = _scroll.VerticalOffset >= _scroll.ScrollableHeight - 8;
            _shownLength = _turn.Thinking.Length;
            _text.Text = _turn.Thinking.ToString().Trim();
            if (thinking && atEnd) _scroll.ScrollToEnd();
        }
    }
}

/// <summary>
/// A built-in tool's result: title, its Markdown, a picture (QR code, colour) with Save and Copy, a link, and for suite
/// tools a button that asks for confirmation before anything changes.
/// </summary>
internal sealed class ToolCard : Border
{
    public ToolCard(ToolOutput o, IChatHost host, MdStyle style, bool readOnly)
    {
        var p = host.P;
        Background = p.Card;
        BorderBrush = p.Line;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(18);
        Padding = new Thickness(16, 8, 8, 14);
        Margin = new Thickness(0, 0, 0, 8);
        var stack = new StackPanel();
        var head = new DockPanel { MinHeight = 44 };
        var copy = ChatUi.SmallAction(p, Glyph.Copy, "Copy " + o.Title, () => host.Copy(Md.Plain(AIText.StripPageMarkers(o.Markdown ?? o.Text)), "Copied"));
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);
        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Ui.Icon(o.Instant ? "" : "", 14, p.AccentText));
        var tt = Ui.Text(o.Title, 14.5, p.Text, FontWeights.SemiBold);
        tt.Margin = new Thickness(8, 0, 0, 0);
        title.Children.Add(tt);
        head.Children.Add(title);
        stack.Children.Add(head);

        var md = new MarkdownView(style) { Margin = new Thickness(0, 2, 8, 0) };
        md.SetText(AIText.StripPageMarkers(o.Markdown ?? o.Text));
        stack.Children.Add(md);

        if (o.Png is { Length: > 0 } png && ChatUi.FromBytes(png) is { } bmp)
        {
            double side = Math.Min(240, Math.Max(96, bmp.PixelWidth));
            var img = new Image { Source = bmp, Width = side, Height = side * bmp.PixelHeight / Math.Max(1, bmp.PixelWidth), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            RenderOptions.SetBitmapScalingMode(img, bmp.PixelWidth < side ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality); // QR codes stay sharp
            AutomationProperties.SetName(img, o.Title);
            stack.Children.Add(img);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 6, 0, 0) };
            var save = new GlassButton("", "Save", glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 6, 0) };
            save.SetForeground(p.Text);
            save.Click += () => host.SavePng(png, o.Title);
            var copyPic = new GlassButton(Glyph.Copy, "Copy picture", glyphSize: 13) { MinHeight = 44 };
            copyPic.SetForeground(p.Text);
            copyPic.Click += () => host.CopyPng(png);
            row.Children.Add(save);
            row.Children.Add(copyPic);
            stack.Children.Add(row);
        }
        if (o.Url is { Length: > 0 } url && (AIWindow.IsWebUrl(url) || PageLink.Parse(url) is not null))
        {
            var link = new GlassButton(AIWindow.IsWebUrl(url) ? Glyph.Globe : Glyph.Document, AIWindow.IsWebUrl(url) ? SourceBadge.Host(url) : Path.GetFileName(PageLink.Parse(url)!.Value.Path), glyphSize: 13)
            { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 8, 0, 0) };
            link.SetRest(Brushes.Transparent);
            link.BorderThickness = new Thickness(0);
            link.SetForeground(p.AccentText);
            link.ToolTip = url;
            AutomationProperties.SetName(link, "Open " + url);
            link.Click += () => host.OpenLink(url);
            stack.Children.Add(link);
        }
        if (o.Action is { } action && !readOnly)
        {
            var act = new GlassButton("", action.Label, accent: true, glyphSize: 13) { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            act.ToolTip = "Shows what will be added; nothing changes until you confirm";
            act.Click += () => host.RunAction(action);
            stack.Children.Add(act);
        }
        Child = stack;
        AutomationProperties.SetName(this, o.Title);
    }
}

/// <summary>Pictures from the search, as a sideways strip. Thumbnails load only once the strip is on screen.</summary>
internal sealed class ImageStrip : StackPanel
{
    public ImageStrip(IReadOnlyList<ImageHit> images, IChatHost host)
    {
        var p = host.P;
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Ui.Icon("", 14, p.SubText));
        var ht = Ui.Text($"Pictures · {images.Count}", 13.5, p.SubText, FontWeights.SemiBold);
        ht.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(ht);
        Children.Add(head);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var hit in images.Take(24))
        {
            double h = 112;
            double w = hit.Width > 0 && hit.Height > 0 ? Math.Clamp(h * hit.Width / hit.Height, 84, 200) : 150;
            var tile = new LazyImage(hit.ThumbnailUrl.Length > 0 ? hit.ThumbnailUrl : hit.ImageUrl, w, h, p, host.LoadWebImages) { Margin = new Thickness(0, 0, 8, 0) };
            tile.ToolTip = string.IsNullOrWhiteSpace(hit.Title) ? SourceBadge.Host(hit.PageUrl) : hit.Title;
            AutomationProperties.SetName(tile, "Picture: " + (string.IsNullOrWhiteSpace(hit.Title) ? SourceBadge.Host(hit.PageUrl) : hit.Title));
            var h2 = hit;
            tile.Tapped += () => host.OpenImage(h2);
            row.Children.Add(tile);
        }
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        ChatUi.ForwardWheel(scroll);
        Children.Add(scroll);
    }
}

/// <summary>A web picture that's downloaded only once it's (nearly) on screen; a tap opens it larger.</summary>
internal sealed class LazyImage : Border
{
    readonly string _url;
    readonly AppPalette _p;
    readonly bool _allowed;
    bool _started;
    DateTime _lastCheck;
    Point _down;
    public event Action? Tapped;

    public LazyImage(string url, double width, double height, AppPalette p, bool allowed)
    {
        _url = url;
        _p = p;
        _allowed = allowed;
        Width = width;
        Height = height;
        CornerRadius = new CornerRadius(12);
        Background = p.Card;
        BorderBrush = p.Line;
        BorderThickness = new Thickness(1);
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        Focusable = true;
        Child = Ui.Icon("", 18, p.SubText);
        Loaded += (_, _) => { if (!_started) LayoutUpdated += OnLayout; };
        Unloaded += (_, _) => LayoutUpdated -= OnLayout;
        MouseLeftButtonDown += (_, e) => _down = e.GetPosition(this);
        MouseLeftButtonUp += (_, e) => { if ((e.GetPosition(this) - _down).Length < 12) { e.Handled = true; Tapped?.Invoke(); } };
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Tapped?.Invoke(); } };
    }

    void OnLayout(object? sender, EventArgs e)
    {
        if (_started || !IsVisible) return;
        var now = DateTime.UtcNow;
        if (now - _lastCheck < TimeSpan.FromMilliseconds(120)) return;
        _lastCheck = now;
        if (Window.GetWindow(this) is not { } w || !OnScreen(w)) return;
        _started = true;
        LayoutUpdated -= OnLayout;
        if (_allowed) _ = Load();
    }

    bool OnScreen(Window w)
    {
        try
        {
            var r = TransformToAncestor(w).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight));
            var view = new Rect(-200, -200, w.ActualWidth + 400, w.ActualHeight + 400);
            return r.IntersectsWith(view);
        }
        catch (InvalidOperationException) { return false; }
    }

    async Task Load()
    {
        var bmp = await WebImages.LoadAsync(_url, (int)Math.Ceiling(Height * 2), byHeight: true);
        if (bmp is null) return;
        ChatUi.SetPicture(this, bmp, _p);
        Anim.FadeIn(this, 160);
    }
}

/// <summary>Downloads search pictures (public addresses only, at most 4 MB, a few at a time) and keeps the last ones decoded.</summary>
internal static class WebImages
{
    const int MaxBytes = 4 * 1024 * 1024;
    static readonly System.Net.Http.HttpClient Http = MakeHttp();
    static readonly SemaphoreSlim Gate = new(4);
    static readonly Dictionary<string, BitmapSource> Cache = new();
    static readonly Queue<string> Order = new();

    static System.Net.Http.HttpClient MakeHttp()
    {
        var h = new System.Net.Http.HttpClient(NetGuard.CreatePageHandler()) { Timeout = TimeSpan.FromSeconds(12) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) ArctoliteAI/2.2");
        return h;
    }

    /// <summary>The picture decoded at about <paramref name="decode"/> pixels (width, or height when <paramref name="byHeight"/>), or null.</summary>
    public static async Task<BitmapSource?> LoadAsync(string url, int decode, bool byHeight = false)
    {
        if (!NetGuard.IsPublicUrl(url)) return null;
        var key = url + "|" + decode + (byHeight ? "h" : "w");
        if (Cache.TryGetValue(key, out var hit)) return hit;
        byte[]? bytes = null;
        await Gate.WaitAsync();
        try
        {
            bytes = await Task.Run(async () =>
            {
                try
                {
                    using var resp = await Http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                    if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > MaxBytes) return null;
                    if (resp.Content.Headers.ContentType?.MediaType is { } mt && !mt.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && mt != "application/octet-stream") return null;
                    await using var s = await resp.Content.ReadAsStreamAsync();
                    using var ms = new MemoryStream();
                    var buf = new byte[81920];
                    int n;
                    while ((n = await s.ReadAsync(buf)) > 0)
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > MaxBytes) return null;
                    }
                    return ms.ToArray();
                }
                catch { return null; }
            });
        }
        finally { Gate.Release(); }
        if (bytes is null) return null;
        BitmapSource? bmp;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = new MemoryStream(bytes);
            if (byHeight) bi.DecodePixelHeight = decode; else bi.DecodePixelWidth = decode;
            bi.EndInit();
            bi.Freeze();
            bmp = bi;
        }
        catch { return null; }
        Cache[key] = bmp;
        Order.Enqueue(key);
        while (Order.Count > 160) Cache.Remove(Order.Dequeue());
        return bmp;
    }
}
