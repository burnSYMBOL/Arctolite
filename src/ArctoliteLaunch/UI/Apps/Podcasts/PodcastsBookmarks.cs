using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Bookmarks: mark the moment playing (the Bookmark button in Now Playing, or B) with an optional note; see them per
/// episode (Now Playing › Bookmarks), per show (the show's page) or all together (Library › Bookmarks); tap one to
/// play from there; edit the note or the time; delete (with Undo).
/// </summary>
public sealed partial class PodcastsWindow
{
    const string BookmarkGlyph = "", EditGlyph = "";

    /// <summary>Bookmarks the moment playing now; the toast offers to add a note.</summary>
    void AddBookmark()
    {
        if (_player.Episode is not { } e) { Toast("Play an episode to bookmark a moment in it."); return; }
        var show = Store.ShowOf(e);
        var (b, added) = Store.Bookmarks.Add(e.Id, e.PodcastId, _player.Position, e.Title, show?.Title ?? "");
        Store.BookmarksChanged();
        Toast((added ? "Bookmarked " : "Already bookmarked at ") + Playback.Clock(b.Position), b.Note is null ? "Add Note" : "Edit Note", () => _ = EditBookmark(b));
        if (NowPlayingOpen) BuildNowPlaying();
    }

    async Task EditBookmark(Bookmark b)
    {
        var result = await Sheets.Show<(string note, double? at)?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Bookmark", b.EpisodeTitle + (b.ShowTitle.Length > 0 ? " · " + b.ShowTitle : "")));
            s.Children.Add(Ui.Text("Time", 13, Theme.SubText));
            var time = new GlassTextBox("Time (like 12:34)", Playback.Clock(b.Position), 17) { Margin = new Thickness(0, 4, 0, 12) };
            s.Children.Add(time);
            s.Children.Add(Ui.Text("Note", 13, Theme.SubText));
            var note = new GlassTextBox("What's here? (optional)", b.Note ?? "", 17) { Margin = new Thickness(0, 4, 0, 0) };
            note.Box.AcceptsReturn = true;
            note.Box.TextWrapping = TextWrapping.Wrap;
            note.Box.MinHeight = 90;
            note.Box.VerticalContentAlignment = VerticalAlignment.Top;
            s.Children.Add(note);
            var error = Ui.Text("", 13, Theme.Danger, wrap: true);
            s.Children.Add(error);
            var cancel = new GlassButton(null, "Cancel");
            var save = new GlassButton(null, "Save", accent: true);
            cancel.Click += () => done(null);
            save.Click += () =>
            {
                var at = BookmarkList.ParseClock(time.Text);
                if (at is null) { error.Text = "Type the time like 12:34 or 1:02:03."; return; }
                done((note.Text, at));
            };
            note.Loaded += (_, _) => { note.Box.Focus(); note.Box.CaretIndex = note.Box.Text.Length; };
            s.Children.Add(SheetHost.Buttons(cancel, save));
            return s;
        }, 520);
        if (result is not { } r) return;
        Store.Bookmarks.Update(b.Id, r.note, r.at);
        Store.BookmarksChanged();
        Toast("Bookmark saved");
        AfterBookmarksChanged();
    }

    void DeleteBookmark(Bookmark b)
    {
        Store.Bookmarks.Remove(b.Id);
        Store.BookmarksChanged();
        AfterBookmarksChanged();
        Toast("Bookmark deleted", "Undo", () => { Store.Bookmarks.Restore(b); Store.BookmarksChanged(); AfterBookmarksChanged(); });
    }

    void AfterBookmarksChanged()
    {
        if (NowPlayingOpen) BuildNowPlaying();
        else RefreshPage();
    }

    /// <summary>Plays the bookmark's episode from the bookmarked moment.</summary>
    void JumpTo(Bookmark b)
    {
        if (Store.Episode(b.EpisodeId) is not { } e) { Toast("That episode is no longer in your library."); return; }
        Play(e, b.Position);
    }

    /// <summary>One bookmark: the time, the note, when it was made; tap to play from there; edit and delete buttons.</summary>
    FrameworkElement BookmarkRow(Bookmark b, bool showEpisode)
    {
        var row = new DockPanel { Background = Brushes.Transparent, MinHeight = 60 };
        var time = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.AccentSoft, MinWidth = 72,
            Child = new TextBlock { Text = Playback.Clock(b.Position), FontFamily = Theme.UiFont, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = P.Text, HorizontalAlignment = HorizontalAlignment.Center },
        };
        DockPanel.SetDock(time, Dock.Left);
        row.Children.Add(time);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(IconButton(EditGlyph, "Edit the bookmark", () => _ = EditBookmark(b), 44));
        tools.Children.Add(IconButton(Trash, "Delete the bookmark", () => DeleteBookmark(b), 44));
        DockPanel.SetDock(tools, Dock.Right);
        row.Children.Add(tools);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 8, 6) };
        var note = Text(b.Note ?? "No note", 15, sub: b.Note is null, wrap: true);
        names.Children.Add(note);
        var detail = (showEpisode ? b.EpisodeTitle + " · " : "") + b.Created.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
        var d = Text(detail, 13, sub: true);
        d.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(d);
        row.Children.Add(names);
        var sep = Separator(84);
        var g = new Grid();
        g.Children.Add(row);
        g.Children.Add(sep);
        AutomationProperties.SetName(g, $"Bookmark at {Playback.Clock(b.Position)}" + (b.Note is null ? "" : ": " + b.Note));
        g.ToolTip = "Play from " + Playback.Clock(b.Position);
        Kit.Pressable(g, () => JumpTo(b), () => ShowMenu(new List<MenuItemSpec>
        {
            new(G.Play, "Play from " + Playback.Clock(b.Position), () => JumpTo(b)),
            new(EditGlyph, "Edit", () => _ = EditBookmark(b)),
            new(G.Copy, "Copy", () => { CopyText($"{b.ShowTitle} — {b.EpisodeTitle} @ {Playback.Clock(b.Position)}" + (b.Note is null ? "" : ": " + b.Note)); Toast("Copied"); }),
            new(Trash, "Delete", () => DeleteBookmark(b), Danger: true),
        }, g, b.Note ?? Playback.Clock(b.Position)));
        return g;
    }

    /// <summary>Now Playing › Bookmarks: this episode's.</summary>
    FrameworkElement EpisodeBookmarksPanel(Episode e)
    {
        var s = new StackPanel();
        var list = Store.Bookmarks.ForEpisode(e.Id);
        var add = Pill(BookmarkGlyph, "Bookmark This Moment (B)", AddBookmark);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 0, 0, 10);
        s.Children.Add(add);
        if (list.Count == 0) s.Children.Add(Text("No bookmarks in this episode yet. Press B, or the button, to mark the moment that's playing.", 15, sub: true, wrap: true));
        foreach (var b in list) s.Children.Add(BookmarkRow(b, showEpisode: false));
        if (Store.Bookmarks.CountFor() > list.Count)
        {
            var all = Pill(BookmarkGlyph, "All Bookmarks", () => { HideNowPlaying(); OpenBookmarks(null); });
            all.HorizontalAlignment = HorizontalAlignment.Left;
            all.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(all);
        }
        return s;
    }

    /// <summary>The bookmarks page: a show's (or every show's), grouped by episode, with a search box.</summary>
    void OpenBookmarks(Podcast? show) => Push(show is null ? "Bookmarks" : show.Title + " · Bookmarks", () => BuildBookmarks(show?.Id));

    string _bookmarkQuery = "";

    FrameworkElement BuildBookmarks(string? podcastId)
    {
        var s = PageStack();
        int count = Store.Bookmarks.CountFor(podcastId);
        if (count == 0)
        {
            s.Children.Add(Text("No bookmarks yet. While an episode plays, press B (or Bookmark in Now Playing) to mark the moment — add a note if you like.", 16, sub: true, wrap: true));
            return Page(s);
        }
        s.Children.Add(Text(count == 1 ? "1 bookmark" : $"{count} bookmarks", 14, sub: true));
        var search = new GlassTextBox("Search notes, episodes and shows", _bookmarkQuery, 16) { Margin = new Thickness(0, 10, 0, 6), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
        s.Children.Add(search);
        var results = new StackPanel();
        s.Children.Add(results);
        void Fill()
        {
            results.Children.Clear();
            var q = _bookmarkQuery.Trim();
            if (q.Length > 0)
            {
                var found = Store.Bookmarks.Search(q).Where(b => podcastId is null || b.PodcastId == podcastId).ToList();
                if (found.Count == 0) { var none = Text("No bookmarks match.", 15, sub: true); none.Margin = new Thickness(0, 12, 0, 0); results.Children.Add(none); }
                foreach (var b in found) results.Children.Add(BookmarkRow(b, showEpisode: true));
                return;
            }
            foreach (var (episodeId, marks) in Store.Bookmarks.Grouped(podcastId))
            {
                var first = marks[0];
                var ep = Store.Episode(episodeId);
                var head = new DockPanel { Margin = new Thickness(0, 22, 0, 6), Background = Brushes.Transparent };
                var art = ArtTile(ep?.Image ?? Store.Show(first.PodcastId)?.ArtworkUrl, 44, 8);
                art.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(art, Dock.Left);
                head.Children.Add(art);
                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var t = Text(ep?.Title ?? first.EpisodeTitle, 17, weight: FontWeights.SemiBold, wrap: true);
                names.Children.Add(t);
                if (podcastId is null) names.Children.Add(Text(Store.Show(first.PodcastId)?.Title ?? first.ShowTitle, 13, sub: true));
                head.Children.Add(names);
                if (ep is not null) Kit.Pressable(head, () => OpenEpisode(ep));
                results.Children.Add(head);
                foreach (var b in marks) results.Children.Add(BookmarkRow(b, showEpisode: false));
            }
        }
        search.Box.TextChanged += (_, _) => { _bookmarkQuery = search.Text; Fill(); };
        Fill();
        return Page(s);
    }
}
