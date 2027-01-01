using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>Playlists (ready-made, by rules and by hand), history, statistics, single episodes found in Apple's directory, and transcripts.</summary>
public sealed partial class PodcastsWindow
{
    static readonly string[] LibrarySorts = ["Newest Episode First", "By Name", "When Followed"];
    GlassTextBox? _libraryBox; string _libraryQuery = "";
    IEnumerable<Podcast> LibraryOrder() => Store.Settings.LibrarySort switch
    {
        1 => Store.Shows.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase), 2 => Store.Shows.OrderByDescending(x => x.Added),
        _ => Store.Shows.OrderByDescending(x => x.NewCount > 0).ThenByDescending(x => Store.EpisodesOf(x.Id).Select(e => e.Published).DefaultIfEmpty().Max()),
    };
    Control ShowRow(Podcast show)
    {
        var row = new DockPanel { Background = Brushes.Transparent }; var art = ArtTile(show.ArtworkUrl, 58, 8); art.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(art, Dock.Left); row.Children.Add(art); var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Text("Show" + (show.NewCount > 0 ? $" · {show.NewCount} new" : ""), 13, sub: true)); t.Children.Add(Text(show.Title, 16, weight: FontWeights.SemiBold)); if (show.Author is { Length: > 0 } a) t.Children.Add(Text(a, 13, sub: true)); row.Children.Add(t);
        var g = new Grid { Background = Brushes.Transparent }; g.Children.Add(row); g.Children.Add(Separator(72)); AutomationProperties.SetName(g, show.Title); Kit.Pressable(g, () => OpenShow(show), () => ShowMenuFor(show, g)); return g;
    }

    // ───────── single episodes from the directory ─────────

    bool _findEpisodes; List<FoundEpisode>? _found;
    Control FoundRow(FoundEpisode f)
    {
        var row = new DockPanel { Background = Brushes.Transparent }; var art = ArtTile(f.Artwork, 58, 8); art.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(art, Dock.Left); row.Children.Add(art);
        var play = IconButton(G.Play, "Play " + f.Title, () => _ = OpenFound(f, true), 46); play.SetForeground(AccentBrush); DockPanel.SetDock(play, Dock.Right); row.Children.Add(play);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; var when = f.Published.LocalDateTime; t.Children.Add(Text(f.Show + " · " + (when.Year == DateTime.Now.Year ? when.ToString("d MMM") : when.ToString("d MMM yyyy")) + (f.Seconds > 0 ? " · " + Playback.Length(f.Seconds) : ""), 13, sub: true)); var name = Text(f.Title, 16, weight: FontWeights.SemiBold, wrap: true); name.MaxHeight = 44; name.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(name); row.Children.Add(t);
        var g = new Grid { Background = Brushes.Transparent }; g.Children.Add(row); g.Children.Add(Separator(72)); AutomationProperties.SetName(g, f.Title); Kit.Pressable(g, () => _ = OpenFound(f, false)); return g;
    }
    async Task OpenFound(FoundEpisode f, bool play)
    {
        Toast("Opening “" + f.Title + "”…"); try { var e = await Store.OpenFoundAsync(f); Toasts.Hide(); if (play) Play(e); else OpenEpisode(e); } catch (Exception x) { Toast("Couldn't open this episode: " + PodcastWeb.Kind(x)); }
    }

    // ───────── playlists ─────────

    /// <summary>The ready-made ones: always there, filled by themselves.</summary>
    static readonly (string Glyph, EpisodeList List)[] ReadyMade =
    [
        ("sf:circle.lefthalf.filled", new() { Id = "progress", Name = "In Progress", Smart = true, State = 2 }), ("sf:circle", new() { Id = "unplayed", Name = "Unplayed", Smart = true, State = 1 }), (Downloaded, new() { Id = "downloaded", Name = "Downloaded", Smart = true, Downloaded = true }),
        (Starred, new() { Id = "starred", Name = "Starred", Smart = true, Starred = true }), ("sf:video", new() { Id = "video", Name = "Video", Smart = true, Video = true }), ("sf:calendar", new() { Id = "week", Name = "This Week", Smart = true, Days = 7 }),
    ];
    internal void OpenPlaylists() => Push("Playlists", BuildPlaylists);
    Control BuildPlaylists()
    {
        var s = PageStack(); var tools = new WrapPanel(); void Tool(string g, string t, Action a) { var p = Pill(g, t, a); p.Margin = new Thickness(0, 0, 10, 8); tools.Children.Add(p); }
        Tool(G.Add, "New Playlist", () => _ = NewPlaylist(null)); Tool("sf:line.3.horizontal.decrease.circle", "New Filter", () => _ = EditRules(new EpisodeList { Smart = true, State = 1 }, true)); s.Children.Add(tools);
        void Row(string glyph, EpisodeList l, bool own)
        {
            int n = Store.InList(l).Count; var row = new DockPanel { Height = 60, Background = Brushes.Transparent }; var i = Ui.Icon(glyph, 20, AccentBrush); i.Width = 44; DockPanel.SetDock(i, Dock.Left); row.Children.Add(i);
            if (own) { GlassButton? m = null; m = IconButton(G.More, "More for " + l.Name, () => PlaylistMenu(l, m!), 44); DockPanel.SetDock(m, Dock.Right); row.Children.Add(m); }
            var c = Text(n == 0 ? "" : n.ToString(), 14, sub: true); c.Margin = new Thickness(8, 0, 12, 0); DockPanel.SetDock(c, Dock.Right); row.Children.Add(c); row.Children.Add(Text(l.Name, 16, weight: FontWeights.SemiBold)); var g = new Grid { Background = Brushes.Transparent }; g.Children.Add(row); g.Children.Add(Separator(44)); AutomationProperties.SetName(g, l.Name + (n == 0 ? "" : $", {n}")); Kit.Pressable(g, () => OpenPlaylist(l), own ? () => PlaylistMenu(l, g) : null); s.Children.Add(g);
        }
        s.Children.Add(Section("Always There")); foreach (var (g, l) in ReadyMade) Row(g, l, false); s.Children.Add(Section("Yours"));
        if (Store.Settings.Playlists.Count == 0) s.Children.Add(Text("A playlist holds episodes you put in it. A filter fills itself by rules, such as “unplayed, under 30 minutes”.", 15, sub: true, wrap: true));
        foreach (var l in Store.Settings.Playlists) Row(l.Smart ? "sf:line.3.horizontal.decrease.circle" : ListGlyph, l, true); return Page(s);
    }
    void PlaylistMenu(EpisodeList l, Control at)
    {
        var items = new List<MenuItemSpec> { new(G.Play, "Play", () => PlayList(l, false)), new(G.Queue, "Add All to Up Next", () => PlayList(l, true)), new("-", "-", null) }; if (l.Smart) items.Add(new(G.Settings, "Change the Rules…", () => _ = EditRules(l, false)));
        items.Add(new(EditGlyph, "Rename…", async () => { if (await Sheets.Prompt("Rename", "Name", l.Name) is { } n && n.Trim().Length > 0) { l.Name = n.Trim(); Store.ListsChanged(); } }));
        items.Add(new(Trash, "Delete", () => { int i = Store.Settings.Playlists.IndexOf(l); if (i < 0) return; Store.Settings.Playlists.RemoveAt(i); Store.ListsChanged(); if (_stack.Count > 2 && _stack[^1].title == l.Name) GoBack(); Toast("“" + l.Name + "” deleted", "Undo", () => { Store.Settings.Playlists.Insert(Math.Min(i, Store.Settings.Playlists.Count), l); Store.ListsChanged(); }); }, Danger: true)); ShowMenu(items, at, l.Name);
    }
    void PlayList(EpisodeList l, bool queueOnly)
    {
        var all = Store.InList(l).Take(200).ToList(); if (all.Count == 0) { Toast("There's nothing in it."); return; } if (queueOnly) { foreach (var e in all) if (e.Id != _player.Episode?.Id) _queue.Add(e.Id); SaveState(); UpdateMini(); Toast(all.Count == 1 ? "Added to Up Next" : $"{all.Count} episodes added to Up Next"); return; }
        foreach (var e in all.Skip(1).Reverse()) _queue.PlayNext(e.Id); Play(all[0]); RefreshPage(); Toast("Playing “" + l.Name + "”");
    }
    internal void OpenPlaylist(EpisodeList l) => Push(l.Name, () => BuildPlaylist(l));
    Control BuildPlaylist(EpisodeList l)
    {
        var all = Store.InList(l); var head = new StackPanel(); var tools = new WrapPanel(); void Tool(string g, string t, Action a, bool filled = false) { var p = Pill(g, t, a, filled); p.Margin = new Thickness(0, 0, 10, 8); tools.Children.Add(p); } bool own = Store.Settings.Playlists.Contains(l);
        if (all.Count > 0) { Tool(G.Play, "Play", () => PlayList(l, false), true); Tool(G.Queue, "Add All to Up Next", () => PlayList(l, true)); } if (own) { GlassButton? m = null; m = Pill(G.More, "More", () => PlaylistMenu(l, m!)); m.Margin = new Thickness(0, 0, 10, 8); tools.Children.Add(m); } head.Children.Add(tools);
        double sum = all.Sum(e => Math.Max(0, e.Duration - e.Position)); var about = Text(all.Count == 0 ? l.Smart ? "No episodes match right now." : "Nothing in here yet. “Add to Playlist…” is in every episode's ⋯ menu." : (all.Count == 1 ? "1 episode" : $"{all.Count} episodes") + (sum > 60 ? " · " + LongTime(sum) : "") + (l.Smart ? " · " + Rules(l) : ""), 14, sub: true, wrap: true); about.Margin = new Thickness(0, 6, 0, 8); head.Children.Add(about);
        if (l.Smart || all.Count > 150) { var grid = new VirtualGrid { Header = head }; grid.Set(all.Count, i => EpisodeRow(all[i], showArt: true), _ => 104); return grid; }
        var s = PageStack(); s.Children.Add(head); var rows = new StackPanel(); s.Children.Add(rows); // by hand: rows can be dragged into another order
        for (int i = 0; i < all.Count; i++)
        {
            var e = all[i]; var row = new DockPanel(); var grip = DragRows.Handle(rows, row, i, all.Count, (from, to) => { var ids = all.Select(x => x.Id).ToList(); var id = ids[from]; ids.RemoveAt(from); ids.Insert(to, id); l.Episodes = ids; Store.ListsChanged(); }, P.SubText); DockPanel.SetDock(grip, Dock.Left); row.Children.Add(grip);
            var no = IconButton(G.Close, "Remove from " + l.Name, () => { int at = l.Episodes.IndexOf(e.Id); l.Episodes.Remove(e.Id); Store.ListsChanged(); Toast("Removed from “" + l.Name + "”", "Undo", () => { l.Episodes.Insert(Math.Clamp(at, 0, l.Episodes.Count), e.Id); Store.ListsChanged(); }); }, 40); DockPanel.SetDock(no, Dock.Right); row.Children.Add(no); row.Children.Add(EpisodeRow(e, showArt: true)); rows.Children.Add(row);
        }
        return Page(s);
    }
    string Rules(EpisodeList l)
    {
        var r = new List<string>(); if (l.State > 0) r.Add(new[] { "", "unplayed", "in progress", "played" }[l.State]); if (l.Downloaded) r.Add("downloaded"); if (l.Starred) r.Add("starred"); if (l.Video) r.Add("video"); if (l.Days > 0) r.Add(l.Days == 1 ? "last day" : $"last {l.Days} days"); if (l.MinMinutes > 0) r.Add($"{l.MinMinutes} minutes or longer"); if (l.MaxMinutes > 0) r.Add($"up to {l.MaxMinutes} minutes"); if (l.Shows.Count > 0) r.Add(l.Shows.Count == 1 ? Store.Show(l.Shows[0])?.Title ?? "1 show" : $"{l.Shows.Count} shows"); return r.Count == 0 ? "every episode" : string.Join(", ", r);
    }
    async Task NewPlaylist(Episode? first)
    {
        if (await Sheets.Prompt("New Playlist", "Name", "", "Create") is not { } n) return; n = n.Trim(); if (n.Length == 0) n = "Playlist"; var l = new EpisodeList { Name = n }; if (first is not null) { Store.Keep(first); l.Episodes.Add(first.Id); } Store.Settings.Playlists.Add(l); Store.ListsChanged(); if (first is null) OpenPlaylist(l); else Toast("Added to “" + n + "”");
    }
    async void AddToPlaylist(Episode e)
    {
        var mine = Store.Settings.Playlists.Where(l => !l.Smart).ToList(); if (mine.Count == 0) { await NewPlaylist(e); return; } int i = await Sheets.Pick("Add to Playlist", [(G.Add, "New Playlist…"), .. mine.Select(l => (l.Episodes.Contains(e.Id) ? Check : ListGlyph, l.Name))], e.Title);
        if (i < 0) return; if (i == 0) { await NewPlaylist(e); return; } var to = mine[i - 1]; if (to.Episodes.Contains(e.Id)) { Toast("It's in “" + to.Name + "” already"); return; } Store.Keep(e); to.Episodes.Add(e.Id); Store.ListsChanged(); Toast("Added to “" + to.Name + "”");
    }
    async Task EditRules(EpisodeList l, bool fresh)
    {
        var x = System.Text.Json.JsonSerializer.Deserialize<EpisodeList>(System.Text.Json.JsonSerializer.Serialize(l, AppHost.Json), AppHost.Json)!; var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(4, 0, 18, 0) }; var name = new GlassTextBox("Name", x.Name, 15); s.Children.Add(name); var live = Ui.Text("", 13, Skin.SubText, wrap: true); void Count() { int n = Store.InList(x).Count; live.Text = n == 0 ? "Nothing matches right now." : n == 1 ? "1 episode matches." : $"{n} episodes match."; }
            void Chips(string cap, string[] names, int at, Action<int> set) { s.Children.Add(SettingsCaption(cap)); var c = new ChoiceChips(names, Math.Max(0, at)); c.SelectionChanged += i => { set(i); Count(); }; s.Children.Add(c); }
            Chips("Episodes", ["Any", "Unplayed", "In progress", "Played"], x.State, i => x.State = i); int[] days = [0, 1, 3, 7, 14, 31, 90]; Chips("Published", ["Any time", "Last day", "3 days", "Week", "2 weeks", "Month", "3 months"], Array.IndexOf(days, x.Days), i => x.Days = days[i]);
            (int Min, int Max)[] len = [(0, 0), (0, 15), (0, 30), (0, 60), (30, 0), (60, 0)]; Chips("Length", ["Any", "Up to 15 min", "Up to 30 min", "Up to an hour", "Over 30 min", "Over an hour"], Array.IndexOf(len, (x.MinMinutes, x.MaxMinutes)), i => (x.MinMinutes, x.MaxMinutes) = len[i]);
            void Sw(string t, bool on, Action<bool> set) => s.Children.Add(SwitchRow(t, "", on, v => { set(v); Count(); })); Sw("Only downloaded", x.Downloaded, v => x.Downloaded = v); Sw("Only starred", x.Starred, v => x.Starred = v); Sw("Only video", x.Video, v => x.Video = v); Sw("Oldest first", x.OldestFirst, v => x.OldestFirst = v);
            if (Store.Shows.Count > 0) { s.Children.Add(SettingsCaption("Shows (none ticked: all of them)")); foreach (var show in Store.Shows.OrderBy(q => q.Title, StringComparer.CurrentCultureIgnoreCase)) { var c = new GlassCheckBox(show.Title, null, x.Shows.Contains(show.Id)); c.Changed += on => { if (on) x.Shows.Add(show.Id); else x.Shows.Remove(show.Id); Count(); }; s.Children.Add(c); } } Count();
            var root = new DockPanel(); var h = SheetHost.Header(fresh ? "New Filter" : "Rules", "A list that fills itself with every episode that fits."); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton(null, fresh ? "Create" : "Save", accent: true); go.Click += () => { x.Name = name.Text.Trim(); done(true); }; var b = SheetHost.Buttons(no, go); DockPanel.SetDock(b, Dock.Bottom); root.Children.Add(b); live.Margin = new Thickness(4, 10, 0, 0); DockPanel.SetDock(live, Dock.Bottom); root.Children.Add(live); root.Children.Add(Kit.Scroller(s)); return root;
        }, 600);
        if (ok != true) return; if (x.Name.Length == 0) { var r = Rules(x); x.Name = char.ToUpper(r[0]) + r[1..]; } if (fresh) { Store.Settings.Playlists.Add(x); Store.ListsChanged(); OpenPlaylist(x); return; }
        l.Name = x.Name; l.State = x.State; l.Downloaded = x.Downloaded; l.Starred = x.Starred; l.Video = x.Video; l.Shows = x.Shows; l.Days = x.Days; l.MaxMinutes = x.MaxMinutes; l.MinMinutes = x.MinMinutes; l.OldestFirst = x.OldestFirst; Store.ListsChanged();
    }

    // ───────── history and statistics ─────────

    internal void OpenHistory() => Push("History", BuildHistory);
    Control BuildHistory()
    {
        var all = Store.AllEpisodes.Where(e => e.LastPlayed is not null).OrderByDescending(e => e.LastPlayed).Take(500).ToList(); var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) }; var st = Pill("sf:chart.bar", "Your Listening", OpenStats); st.HorizontalAlignment = HorizontalAlignment.Left; head.Children.Add(st); var t = Text(all.Count == 0 ? "Episodes you play appear here." : all.Count == 1 ? "1 episode played" : $"{all.Count} episodes played, the last one first", 14, sub: true); t.Margin = new Thickness(0, 12, 0, 0); head.Children.Add(t);
        var grid = new VirtualGrid { Header = head }; grid.Set(all.Count, i => EpisodeRow(all[i], showArt: true), _ => 104); return grid;
    }
    void OpenStats() { if (NowPlayingOpen) HideNowPlaying(); Push("Your Listening", BuildStats); }
    Control BuildStats()
    {
        var s = PageStack(); var st = Store.Settings; var big = new WrapPanel(); void Fact(string n, string what) { var p = new StackPanel(); p.Children.Add(Text(n, 26, weight: FontWeights.Bold)); p.Children.Add(Text(what, 14, sub: true)); var c = Card(p, 16, new Thickness(18, 14)); c.MinWidth = 210; c.Margin = new Thickness(0, 0, 12, 12); big.Children.Add(c); }
        Fact(st.Listened < 60 ? "–" : LongTime(st.Listened), "listened" + (st.ListenedSince is { } d ? " since " + d.LocalDateTime.ToString("d MMM yyyy") : "")); Fact(st.Saved < 60 ? "–" : LongTime(st.Saved), "saved by speed and trimming"); int done = Store.AllEpisodes.Count(e => e.Played); Fact(done.ToString(), done == 1 ? "episode played" : "episodes played"); s.Children.Add(big);
        var by = Store.Shows.Concat(Store.Others).Select(p => (Show: p, Time: Store.EpisodesOf(p.Id).Sum(e => e.Played && e.LastPlayed is not null ? e.Duration : e.Position))).Where(x => x.Time > 60).OrderByDescending(x => x.Time).Take(12).ToList();
        if (by.Count > 0) { s.Children.Add(Section("Most Heard")); double top = by[0].Time; foreach (var (show, time) in by) { var row = new DockPanel { Height = 62, Background = Brushes.Transparent }; var art = ArtTile(show.ArtworkUrl, 44, 8); art.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(art, Dock.Left); row.Children.Add(art); var len = Text(LongTime(time), 14, sub: true); len.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(len, Dock.Right); row.Children.Add(len); var m = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; m.Children.Add(Text(show.Title, 15, weight: FontWeights.SemiBold)); var track = new Grid { Height = 5, Margin = new Thickness(0, 6, 0, 0) }; track.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(time, GridUnitType.Star))); track.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(0.001, top - time), GridUnitType.Star))); track.Children.Add(new Border { Background = AccentBrush, CornerRadius = new CornerRadius(2.5) }); m.Children.Add(track); row.Children.Add(m); AutomationProperties.SetName(row, show.Title + ", " + LongTime(time)); Kit.Pressable(row, () => OpenShow(show)); s.Children.Add(row); } }
        s.Children.Add(Text("Counted on this Mac only, since version 1.2.", 13, sub: true)); return Page(s);
    }

    // ───────── transcripts ─────────

    TranscriptView? _talkNow, _talkPage; string? _talkPageOf; readonly Dictionary<string, (List<Cue>? Cues, string? Error)> _talk = new();
    async Task LoadTranscript(Episode e, bool again = false)
    {
        if (!again && _talk.TryGetValue(e.Id, out var had) && had.Error is null) return; _talk[e.Id] = (null, null);
        try { var c = await Store.TranscriptAsync(e); _talk[e.Id] = (c, c.Count == 0 ? "This transcript has no text that can be read." : null); } catch (Exception x) { _talk[e.Id] = (null, "The transcript couldn't be loaded. " + (x is System.Text.Json.JsonException ? "It isn't in a form this app knows." : PodcastWeb.Kind(x))); }
        ShowTalkAgain(e, false);
    }
    /// <summary>The transcript of an episode changed: shows it where it's open.</summary>
    void ShowTalkAgain(Episode e, bool forget = true) { if (forget) _talk.Remove(e.Id); if (NowPlayingOpen && _npPanel == "Transcript" && _player.Episode == e) BuildNowPlaying(); else if (_stack.Count > 0 && _stack[^1].title == "Transcript") RebuildPage(); }
    Control TranscriptPanel(Episode e, double height)
    {
        if (Maker.Of(e) is { } job) return MakingPanel(e, job); if (e.TranscriptUrl is null && !Store.HasMade(e)) return OfferPanel(e);
        if (!_talk.TryGetValue(e.Id, out var t)) { _ = LoadTranscript(e); t = (null, null); }
        if (t.Error is { } bad) { var s = new StackPanel(); s.Children.Add(Text(bad, 15, sub: true, wrap: true)); var again = Pill(G.Refresh, "Try Again", () => _ = LoadTranscript(e, true)); again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(again); if (e.TranscriptUrl is { } url) { var web = Pill(G.Globe, "Open It in the Browser", () => WebLinks.Open(url)); web.HorizontalAlignment = HorizontalAlignment.Left; web.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(web); } if (e.File is not null) { var gap = new Border { Height = 18 }; s.Children.Add(gap); s.Children.Add(OfferPanel(e)); } return s; }
        if (t.Cues is not { } cues) return Text("Loading the transcript…", 15, sub: true);
        var v = new TranscriptView(cues, P, at => Play(e, at), (b) => TranscriptMenu(e, cues, b), IconButton) { Height = Store.HasMade(e) ? height - 26 : height }; if (double.IsNaN(height)) { _talkPage = v; _talkPageOf = e.Id; } else _talkNow = v; if (_player.Episode?.Id == e.Id) v.Follow(_player.Position); if (!Store.HasMade(e)) return v;
        var made = new DockPanel(); var note = Text("Made by this Mac. It may have mistakes.", 12, sub: true); note.Height = 26; DockPanel.SetDock(note, Dock.Top); made.Children.Add(note); made.Children.Add(v); return made;
    }
    void OpenTranscript(Episode e) { if (e.TranscriptUrl is not null || Store.HasMade(e)) _ = LoadTranscript(e); Push("Transcript", () => { _talkShown = e.Id; var s = new DockPanel { Margin = new Thickness(24, 4, 24, 96) }; var h = Text(e.Title, 18, weight: FontWeights.SemiBold, wrap: true); h.Margin = new Thickness(0, 0, 0, 10); DockPanel.SetDock(h, Dock.Top); s.Children.Add(h); s.MaxWidth = 860; s.HorizontalAlignment = HorizontalAlignment.Stretch; s.Children.Add(TranscriptPanel(e, double.NaN)); return s; }); }
    void FollowTalk(double at) { _talkNow?.Follow(at); if (_talkPage is { } p) { if (_stack[^1].title != "Transcript") _talkPage = null; else if (_player.Episode?.Id == _talkPageOf) p.Follow(at); } }
    void TranscriptMenu(Episode e, List<Cue> cues, Control at)
    {
        async void Save(string ext, string text) { if (await Pick.Save(this, "Save the transcript", string.Concat(e.Title.Split(Path.GetInvalidFileNameChars())) + "." + ext, ext) is not { } to) return; try { await Task.Run(() => File.WriteAllText(to, text)); Toast("Saved"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + x.Message); } }
        var items = new List<MenuItemSpec> { new(G.Copy, "Copy All", () => { _ = Ui.Copy(this, Transcript.ToText(cues)); Toast("Copied"); }), new(G.Save, "Save as Text…", () => Save("txt", Transcript.ToText(cues))) }; if (cues.Any(c => c.From >= 0)) items.Add(new("sf:captions.bubble", "Save as Subtitles (SRT)…", () => Save("srt", Transcript.ToSrt(cues)))); if (Store.HasMade(e)) { items.Add(new("-", "-", null)); items.Add(new(Trash, "Delete This Transcript", () => { Store.DropMade(e); ShowTalkAgain(e); Toast("Transcript deleted"); }, Danger: true)); } ShowMenu(items, at, "Transcript");
    }
}

/// <summary>What's said, to read along: the piece being said stands out and stays in view, a click plays from there, and words can be found.</summary>
sealed class TranscriptView : DockPanel
{
    readonly List<Cue> _cues; readonly AppPalette _p; readonly StackPanel _rows = new(); readonly ScrollViewer _scroll; readonly List<Border> _row = new(); readonly TextBlock _count; readonly GlassButton _back; readonly GlassTextBox _find; int _now = -1, _hit = -1; List<int> _hits = new(); bool _follow = true;
    internal bool Following => _follow; internal int Now => _now; internal int Hits => _hits.Count;
    public TranscriptView(List<Cue> cues, AppPalette p, Action<double> seek, Action<Control> menu, Func<string, string, Action, double, GlassButton> icon)
    {
        _cues = cues; _p = p; var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; GlassButton? more = null; more = icon(Glyph.More, "Copy or save the transcript", () => menu(more!), 40); DockPanel.SetDock(more, Dock.Right); top.Children.Add(more);
        var next = icon("sf:chevron.down", "Next match", () => Step(1), 40); var prev = icon("sf:chevron.up", "Previous match", () => Step(-1), 40); foreach (var b in new[] { next, prev }) { DockPanel.SetDock(b, Dock.Right); top.Children.Add(b); } _count = Ui.Text("", 13, p.SubText); _count.Margin = new Thickness(8, 0, 4, 0); DockPanel.SetDock(_count, Dock.Right); top.Children.Add(_count);
        _find = new GlassTextBox("Find in the transcript", "", 14); _find.Box.TextChanged += (_, _) => Find(); _find.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Step(e.KeyModifiers == KeyModifiers.Shift ? -1 : 1); } }; top.Children.Add(_find); DockPanel.SetDock(top, Dock.Top); Children.Add(top);
        for (int i = 0; i < cues.Count; i++)
        {
            var c = cues[i]; var body = new TextBlock { FontFamily = Skin.UiFont, FontSize = 15, LineHeight = 23, TextWrapping = TextWrapping.Wrap, Foreground = p.Text }; var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(c.From >= 0 ? 64 : 0))); g.ColumnDefinitions.Add(new ColumnDefinition()); if (c.From >= 0) { var t = Ui.Text(Playback.Clock(c.From), 12, p.SubText); t.VerticalAlignment = VerticalAlignment.Top; t.Margin = new Thickness(0, 4, 0, 0); g.Children.Add(t); }
            var words = new StackPanel(); if (c.Who is { } who) words.Children.Add(Ui.Text(who, 13, p.SubText, FontWeights.SemiBold)); words.Children.Add(body); Grid.SetColumn(words, 1); g.Children.Add(words); var row = new Border { Child = g, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6), Background = Brushes.Transparent, Tag = body }; body.Text = c.Text; AutomationProperties.SetName(row, c.Text); if (c.From >= 0) Kit.Pressable(row, () => { _follow = true; seek(c.From); }); _row.Add(row); _rows.Children.Add(row);
        }
        _scroll = Kit.Scroller(_rows); _rows.Margin = new Thickness(0, 0, 14, 0); _scroll.AddHandler(PointerWheelChangedEvent, (_, _) => { if (_now >= 0 && _follow) { _follow = false; Back(); } }, RoutingStrategies.Tunnel); _back = new GlassButton("sf:arrow.down.to.line", "Back to Now", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8), IsVisible = false }; _back.Click += () => { _follow = true; Back(); Show(_now); }; var all = new Grid(); all.Children.Add(_scroll); all.Children.Add(_back); Children.Add(all); _scroll.Loaded += (_, _) => Show(_now);
    }
    void Back() => _back.IsVisible = !_follow && _now >= 0;
    public void Follow(double at) { int i = Transcript.At(_cues, at); if (i == _now) return; int was = _now; _now = i; Paint(was); Paint(i); if (_follow) Show(i); Back(); }
    void Show(int i) { if (i < 0 || i >= _row.Count || _scroll.Viewport.Height <= 0) return; var r = _row[i].Bounds; double y = r.Center.Y - _scroll.Viewport.Height * 0.4; Anim.To(_offset, OffsetY.YProperty, Math.Clamp(y, 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)), 260, Anim.Decelerate, null, _scroll.Offset.Y); if (!_wired) { _wired = true; _offset.PropertyChanged += (_, e) => { if (e.Property == OffsetY.YProperty) _scroll.Offset = new Vector(0, _offset.GetValue(OffsetY.YProperty)); }; } }
    sealed class OffsetY : AvaloniaObject { public static readonly StyledProperty<double> YProperty = AvaloniaProperty.Register<OffsetY, double>("Y"); } readonly OffsetY _offset = new(); bool _wired;
    void Paint(int i) { if (i >= 0 && i < _row.Count) _row[i].Background = i == _now ? new SolidColorBrush(_p.IsLight ? Color.FromArgb(0xB0, 255, 255, 255) : Color.FromArgb(0x26, 255, 255, 255)) : Brushes.Transparent; }
    void Find()
    {
        var q = _find.Text.Trim(); _hits.Clear(); _hit = -1;
        for (int i = 0; i < _cues.Count; i++)
        {
            var body = (TextBlock)_row[i].Tag!; var s = _cues[i].Text; int at = q.Length < 2 ? -1 : s.IndexOf(q, StringComparison.CurrentCultureIgnoreCase); if (at < 0) { if (body.Inlines is { Count: > 0 }) { body.Inlines.Clear(); } body.Text = s; continue; }
            _hits.Add(i); body.Text = null; body.Inlines!.Clear(); int from = 0; while (at >= 0) { body.Inlines.Add(new Run(s[from..at])); body.Inlines.Add(new Run(s.Substring(at, q.Length)) { Background = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xC8, 0x30)), FontWeight = FontWeight.SemiBold }); from = at + q.Length; at = s.IndexOf(q, from, StringComparison.CurrentCultureIgnoreCase); } body.Inlines.Add(new Run(s[from..]));
        }
        if (_hits.Count > 0) Step(1); else _count.Text = q.Length < 2 ? "" : "Not found";
    }
    void Step(int by) { if (_hits.Count == 0) return; _hit = ((_hit < 0 && by < 0 ? 0 : _hit) + by + _hits.Count) % _hits.Count; _count.Text = $"{_hit + 1} of {_hits.Count}"; _follow = false; Back(); Show(_hits[_hit]); }
}
