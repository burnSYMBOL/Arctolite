using System.Globalization;
using Arctolite.Core.Apps.Player;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's home: "Continue watching" (videos stopped part-way and the next episode of shows you're
/// watching) and the library. It shows when the player opens without a file and from the Home button (pausing
/// the video; "Back to the video" carries on). Also: series detection and the automatic next episode.
/// </summary>
public sealed partial class PlayerWindow
{
    readonly Grid _home = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _homeStack = new() { Margin = new Thickness(28, 62, 28, 30) };
    readonly StackPanel _continueRow = new() { Orientation = Orientation.Horizontal };
    TextBlock _continueHead = null!;
    ScrollViewer _continueScroll = null!;
    GlassButton _homeBack = null!;
    int _homeVersion;

    // Series: the episode playing, and the next one on disk (found in the background).
    EpisodeInfo? _episode;
    bool _episodeMode;
    string? _nextEpisode;
    IReadOnlyList<string>? _nextEpisodeFolder;

    bool HomeShown => _home.Visibility == Visibility.Visible;

    void BuildHome()
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        _homeBack = new GlassButton(Glyph.Play, "Back to the video", accent: true) { MinHeight = 38, Visibility = Visibility.Collapsed };
        _homeBack.Click += () => HideHome();
        DockPanel.SetDock(_homeBack, Dock.Right);
        head.Children.Add(_homeBack);
        var open = new GlassButton("\uE8E5", "Open a file…") { MinHeight = 38, Margin = new Thickness(0, 0, 10, 0) };
        open.Click += OpenDialog;
        DockPanel.SetDock(open, Dock.Right);
        head.Children.Add(open);
        var link = new GlassButton("sf:link", "Open a link…") { MinHeight = 38, Margin = new Thickness(0, 0, 10, 0) }; link.Click += () => _ = OpenLinkSheet(); DockPanel.SetDock(link, Dock.Right); head.Children.Add(link);
        var title = Ui.Text("Arctolite Player", 26, Brushes.White, FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        _homeStack.Children.Add(head);

        _continueHead = SectionHead("Continue watching");
        _homeStack.Children.Add(_continueHead);
        _continueScroll = new ScrollViewer
        {
            Content = _continueRow, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _homeStack.Children.Add(_continueScroll);
        BuildRecent();
        BuildLibrary();

        var scroll = new ScrollViewer { Content = _homeStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _home.Children.Add(scroll);
    }

    TextBlock SectionHead(string text)
    {
        var t = Ui.Text(text, 18, Brushes.White, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 14, 0, 10);
        return t;
    }

    void ApplyHomeLook()
    {
        _home.Background = P.Background; _title.Foreground = _sub.Foreground = P.Text;
        _title.IsVisible = false; _sub.IsVisible = false;
        foreach (var b in TopButtons) b.SetForeground(P.Text);
        _top.Background = P.Background; _top.Padding = new Thickness(_mode == "full" ? 20 : WindowControlsInset, 8, 14, 8);
        foreach (var t in FindTexts(_homeStack)) t.Foreground = t.Tag as string == "sub" ? P.SubText : P.Text;
    }

    static IEnumerable<TextBlock> FindTexts(Control root)
    {
        foreach (var child in Avalonia.LogicalTree.LogicalExtensions.GetLogicalChildren(root).OfType<Control>())
        {
            if (child is TextBlock t) { yield return t; continue; }
            if (child is GlassButton) continue;
            foreach (var x in FindTexts(child)) yield return x;
        }
    }

    /// <summary>The home over everything (the video pauses; the top bar with the window buttons stays).</summary>
    void ShowHome()
    {
        CloseMenu();
        _homePaused = _mp is { IsPlaying: true };
        if (_homePaused && _mp is { } mp) Vlc(() => mp.SetPause(true));
        RememberPosition();
        _homeBack.Visibility = _media is not null && _list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _home.Visibility = Visibility.Visible;
        _bottom.Visibility = Visibility.Collapsed;
        _bigPlay.Visibility = Visibility.Collapsed;
        _cards.Visibility = Visibility.Collapsed;
        _status.Text = "";
        ApplyHomeLook();
        RefreshHome();
        ShowControls();
    }

    bool _homePaused;

    /// <param name="resume">Carry on playing if the home paused the video (not when a new file is about to play).</param>
    void HideHome(bool resume = true)
    {
        if (!HomeShown) return;
        _home.Visibility = Visibility.Collapsed;
        _cards.IsVisible = true;
        _title.IsVisible = true; _title.Foreground = Brushes.White; _sub.Foreground = Brushes.White; _sub.IsVisible = _sub.Text?.Length > 0;
        foreach (var b in TopButtons) b.SetForeground(Skin.Text);
        _top.Background = _shade; _top.Padding = new Thickness(_mode == "full" ? 20 : WindowControlsInset, 8, 14, 26);
        _shownFor = ""; ShowControls();
        UpdatePlayState();
        if (resume && _homePaused && _mp is { IsPlaying: false } mp && mp.State == LibVLCSharp.Shared.VLCState.Paused && _media is not null) Vlc(() => mp.SetPause(false));
        _homePaused = false;
    }

    void ToggleHome() { if (_mode == "pip") TogglePip(); if (HomeShown) { if (_media is not null) HideHome(); } else ShowHome(); }


    /// <summary>Builds the Continue watching row (and the library) off the UI thread from a copy of the history.</summary>
    void RefreshHome()
    {
        int version = ++_homeVersion;
        var snapshot = new PlayerSettings { Positions = new(_s.Positions), Watched = new(_s.Watched) };
        _ = Task.Run(() => WatchHistory.ContinueWatching(snapshot, Links.There, NextEpisodeOnDisk))
            .ContinueWith(t =>
            {
                if (version != _homeVersion || _closed) return;
                FillContinue(t.IsFaulted ? new List<ContinueItem>() : t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        FillHomeRecent();
        RefreshLibrary();
    }

    void FillContinue(List<ContinueItem> items)
    {
        _continueRow.Children.Clear();
        bool any = items.Count > 0;
        _continueHead.Visibility = _continueScroll.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in items) _continueRow.Children.Add(VideoCard(item.Path, item.Fraction, ContinueDetail(item), removable: !item.IsNextEpisode));
    }

    static string ContinueDetail(ContinueItem item)
    {
        if (item.IsNextEpisode) return "Next episode";
        if (item.LengthMs > 0)
        {
            long left = Math.Max(0, item.LengthMs - item.PositionMs);
            return left >= 60_000 ? $"{(int)Math.Round(left / 60_000.0)} min left" : "Almost done";
        }
        return "From " + Fmt(item.PositionMs);
    }

    /// <summary>Title shown for a file: "Show · S01E02 · Title" for episodes, else the cleaned-up name.</summary>
    static string DisplayName(string path)
    {
        if (Links.Is(path)) return Links.Name(path);
        if (EpisodeParser.Parse(path) is { } ep && ep.Show.Length > 0) return ep.Show + " · " + ep.Code + (ep.Title is { Length: > 0 } t ? " · " + t : "");
        var clean = EpisodeParser.Clean(Path.GetFileNameWithoutExtension(path));
        return clean.Length > 0 ? clean : Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>A tile: picture (poster, folder.jpg or a frame from the file), progress bar, title and a detail line.</summary>
    FrameworkElement VideoCard(string path, double progress, string detail, bool removable, double width = 232, string? title = null, Action? onClick = null, string? poster = null,
        (string glyph, string name, Action act)? corner = null, Action<Image>? picture = null)
    {
        double picH = Math.Round(width * 9 / 16);
        var img = new Image { Stretch = Stretch.UniformToFill, Height = picH, Width = width };
        var pic = new Grid { Height = picH, Width = width, ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)) };
        pic.Children.Add(Ui.Icon("\uE714", 34, new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF))));
        ((FrameworkElement)pic.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
        ((FrameworkElement)pic.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        pic.Children.Add(img);
        if (progress > 0)
        {
            var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)) };
            var fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = width * Math.Clamp(progress, 0, 1), Background = CustomAccent ?? Skin.AccentBrush };
            track.Children.Add(fill);
            pic.Children.Add(track);
        }
        if (progress >= 1 && corner is null)
        {
            pic.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), Child = Ui.Icon(Glyph.Check, 13, Brushes.White) });
        }
        var name = Ui.Text(title ?? DisplayName(path), 15, P.Text, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(name, Path.GetFileName(path));
        name.Margin = new Thickness(12, 10, 12, 0);
        var sub = Ui.Text(detail, 13, P.SubText);
        sub.Tag = "sub";
        sub.Margin = new Thickness(12, 2, 12, 12);
        var stack = new StackPanel();
        stack.Children.Add(pic);
        stack.Children.Add(name);
        stack.Children.Add(sub);
        var card = new GlassButton(null) { Child = stack, Width = width, Padding = new Thickness(0), Margin = new Thickness(0, 0, 14, 14), CornerRadius = new CornerRadius(16), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Top };
        card.SetRest(P.Card);
        AutomationProperties.SetName(card, (title ?? DisplayName(path)) + ", " + detail);
        card.OnRightClick(() => ShowMenu([new(Glyph.Play, "Play", () => PlayFromHome(path)), new(Glyph.Folder, "Show in Finder", () => Mac.Reveal(path)), new(WatchHistory.IsWatched(_s, path) ? "\uE7A7" : Glyph.Check, WatchHistory.IsWatched(_s, path) ? "Mark as not watched" : "Mark as watched", () => { WatchHistory.SetWatched(_s, path, !WatchHistory.IsWatched(_s, path), DateTime.UtcNow); _saveQuietly(); RefreshHome(); })], null));
        card.Click += onClick ?? (() => PlayFromHome(path));
        LoadPicture(img, poster ?? path);
        picture?.Invoke(img);

        if (!removable && corner is null) return card;
        // A visible button (not right-click only): take it off the row, or mark it watched.
        var host = new Grid { VerticalAlignment = VerticalAlignment.Top };
        host.Children.Add(card);
        if (corner is { } c)
        {
            var cb = new GlassButton(c.glyph, null, circle: true, glyphSize: 15) { Width = 30, Height = 30, MinWidth = 30, MinHeight = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 6, 0, 0) };
            cb.SetRest(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)));
            cb.SetForeground(Brushes.White);
            AutomationProperties.SetName(cb, c.name);
            cb.ToolTip = c.name;
            cb.Click += c.act;
            host.Children.Add(cb);
            if (!removable) return host;
        }
        var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 13) { Width = 30, Height = 30, MinWidth = 30, MinHeight = 30, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 20, 0) };
        x.SetRest(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)));
        x.SetForeground(Brushes.White);
        AutomationProperties.SetName(x, "Remove from Continue watching");
        x.ToolTip = "Remove from Continue watching";
        x.Click += () =>
        {
            foreach (var k in _s.Positions.Keys.Where(k => WatchHistory.PathOfKey(k).Equals(WatchHistory.WatchedKey(path), StringComparison.OrdinalIgnoreCase)).ToList()) _s.Positions.Remove(k);
            _saveQuietly();
            _continueRow.Children.Remove(host);
        };
        host.Children.Add(x);
        return host;
    }

    /// <summary>The tile's picture, made off the UI thread: a poster file as it is, otherwise a frame of the video.</summary>
    internal static async void LoadPicture(Image img, string source) { if (await Pictures.Load(source, 480) is { } p) img.Source = p; }

    void PlayFromHome(string path)
    {
        if (!Links.There(path)) { Toast("That file isn't there any more"); RefreshHome(); return; }
        HideHome(resume: false);
        Open([path]);
    }

    // ───────── series ─────────

    /// <summary>Lists the folders around an episode and finds the next one. Disk work: call it off the UI thread.</summary>
    static string? NextEpisodeOnDisk(string path) => NextEpisodeWithFolder(path).next;

    static (string? next, IReadOnlyList<string> folder) NextEpisodeWithFolder(string path)
    {
        var folders = EpisodeParser.CandidateFolders(path, d => Directory.EnumerateDirectories(d));
        var files = new List<string>();
        foreach (var f in folders)
        {
            try { files.AddRange(Directory.EnumerateFiles(f).Where(PlayerEngine.IsMedia).Where(x => !PlayerEngine.IsAudio(x) && !Path.GetFileName(x).StartsWith('.'))); } catch { }
        }
        var next = EpisodeParser.NextEpisode(path, files);
        if (next is null) return (null, Array.Empty<string>());
        var dir = Path.GetDirectoryName(next);
        var folder = files.Where(f => string.Equals(Path.GetDirectoryName(f), dir, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, NaturalOrder).ToList();
        return (next, folder);
    }

    /// <summary>A new file: is it an episode? Then find the next one in the background.</summary>
    void DetectEpisode(string path)
    {
        _episode = _isAudio || Links.Is(path) ? null : EpisodeParser.Parse(path);
        _episodeMode = _episode is not null && _s.AutoNextEpisode;
        _nextEpisode = null;
        _nextEpisodeFolder = null;
        if (!_episodeMode) return;
        _ = Task.Run(() => NextEpisodeWithFolder(path)).ContinueWith(t =>
        {
            if (t.IsFaulted || _closed || _list.Count == 0 || !string.Equals(_list[_index], path, StringComparison.OrdinalIgnoreCase)) return;
            (_nextEpisode, _nextEpisodeFolder) = t.Result;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Plays the next episode (from its own folder's list when it's in another season folder).</summary>
    bool PlayNextEpisode()
    {
        if (!_episodeMode || _nextEpisode is not { } next || !File.Exists(next)) return false;
        int i = _list.FindIndex(f => string.Equals(f, next, StringComparison.OrdinalIgnoreCase));
        if (i < 0)
        {
            _list.Clear();
            _list.AddRange(_nextEpisodeFolder is { Count: > 0 } folder ? folder : new[] { next });
            i = Math.Max(0, _list.FindIndex(f => string.Equals(f, next, StringComparison.OrdinalIgnoreCase)));
        }
        _index = i;
        Load(show: false);
        return true;
    }

    /// <summary>Marks the playing video watched once it's nearly over (and keeps its length for progress bars).</summary>
    void CheckWatched(long t, long len)
    {
        if (_currentKey is null || len <= 60_000 || _isAudio) return;
        if (t >= len * WatchHistory.WatchedAt && !WatchHistory.IsWatched(_s, _currentKey))
        {
            WatchHistory.SetWatched(_s, _currentKey, true, DateTime.UtcNow);
            _saveQuietly();
        }
    }
}
