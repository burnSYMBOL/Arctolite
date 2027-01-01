using Arctolite.UI.Apps.Calendar;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;
using Avalonia.Platform.Storage;

namespace Arctolite.UI.Apps.News;

/// <summary>Adding feeds, importing and exporting, the menus of feeds and folders, rules and settings.</summary>
public sealed partial class NewsWindow
{
    /// <summary>How many feeds a starter pack follows (the first ones of its topic).</summary>
    const int PackSize = 6;

    async Task AddSheet(string? initial = null, string? folder = null)
    {
        string? action = null;
        var input = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Add feeds", "Type a website (theverge.com), a feed address, a YouTube channel (@name), or just words to search for."));
            var box = new GlassTextBox("Website, feed address or words", initial ?? "", 16);
            s.Children.Add(box);
            var folders = S.FolderNames.ToList();
            var folderBox = new GlassTextBox("Folder (optional)", folder ?? (_kind == ViewKind.Folder ? _key ?? "" : ""), 14) { Margin = new Thickness(0, 10, 0, 0) };
            s.Children.Add(folderBox);
            if (folders.Count > 0)
            {
                var chips = new ChoiceChips(folders, -1) { Margin = new Thickness(0, 4, 0, 0) };
                chips.SelectionChanged += i => folderBox.Text = folders[i];
                s.Children.Add(new ScrollViewer { Content = chips, MaxHeight = 130, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            }
            void Submit() { if (box.Text.Trim().Length == 0) { box.Box.Focus(); return; } done(box.Text.Trim() + "\n" + folderBox.Text.Trim()); }
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
            folderBox.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
            var or = Ui.Text("OR", 12, Skin.SubText, FontWeight.SemiBold);
            or.Margin = new Thickness(0, 18, 0, 8);
            s.Children.Add(or);
            var row = new WrapPanel();
            void Opt(string glyph, string text, string act)
            {
                var b = new GlassButton(glyph, text) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () => { action = act; done(null); };
                row.Children.Add(b);
            }
            Opt("sf:square.and.arrow.down", "Import OPML or XML file", "opml");
            Opt("sf:doc.on.clipboard", "Paste a list", "paste");
            Opt("sf:checklist", "Popular feeds", "packs");
            s.Children.Add(row);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Add", accent: true);
            cancel.Click += () => done(null);
            go.Click += Submit;
            s.Children.Add(SheetHost.Buttons(cancel, go));
            box.Loaded += (_, _) => box.Box.Focus();
            return s;
        }, 600);
        switch (action)
        {
            case "opml": await ImportOpml(); return;
            case "paste": await PasteSheet(); return;
            case "packs": await PopularSheet(); return;
        }
        if (input?.Split('\n') is [{ Length: > 0 } address, var into, ..]) { if (FeedAddresses.IsAddress(address)) await Subscribe(address, into.Length > 0 ? into : null); else await SearchSheet(address, into.Length > 0 ? into : null); }
    }

    /// <summary>
    /// Sites found by words: the popular feeds that match, and with a click what Wikidata knows. Nothing goes online
    /// before that click.
    /// </summary>
    async Task SearchSheet(string words, string? folder)
    {
        var added = new List<Subscription>(); using var stop = new CancellationTokenSource(); string? again = null;
        var pick = await Sheets.Show<FoundSite?>(done =>
        {
            var dock = new DockPanel(); var top = new StackPanel(); top.Children.Add(SheetHost.Header("Find feeds"));
            var box = new GlassTextBox("Name or topic", words, 16) { Margin = new Thickness(0, 0, 0, 12) }; top.Children.Add(box); DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
            var close = new GlassButton(null, "Done", accent: true); close.Click += () => done(null); var buttons = SheetHost.Buttons(close); DockPanel.SetDock(buttons, Dock.Bottom); dock.Children.Add(buttons);
            var list = new StackPanel { Margin = new Thickness(0, 0, 14, 0) }; dock.Children.Add(Kit.Scroller(list)); string shown = "";
            void Say(string t) { var n = Ui.Text(t, 13, Skin.SubText, wrap: true); n.Margin = new Thickness(4, 6, 0, 8); list.Children.Add(n); }
            void Fill()
            {
                shown = box.Text.Trim(); list.Children.Clear(); if (shown.Length == 0) return;
                if (FeedAddresses.IsAddress(shown)) { var go = new GlassButton(Glyph.Add, "Follow " + shown, accent: true) { HorizontalAlignment = HorizontalAlignment.Left }; go.Click += () => { again = shown; done(null); }; list.Children.Add(go); return; }
                var here = FeedSearch.Here(shown); if (here.Count > 0) { list.Children.Add(SettingsCaption("Popular feeds")); foreach (var (f, topic) in here) list.Children.Add(PopularRow(f, folder ?? topic, added)); } else Say("None of the popular feeds match “" + shown + "”.");
                var ask = new GlassButton(Glyph.Search, "Search the internet for more", accent: here.Count == 0) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) }; ask.Click += () => Go(More(shown, ask)); list.Children.Add(ask);
                Say("Looks “" + shown + "” up in Wikidata, Wikipedia's free list of papers, blogs, podcasts and other sites. Only these words are sent.");
            }
            async Task More(string what, GlassButton ask)
            {
                ask.IsEnabled = false; ask.Text = "Searching…"; List<FoundSite> found;
                try { found = await FeedSearch.Online(what, stop.Token); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                catch (Exception e) { if (shown != what) return; ask.IsEnabled = true; ask.Text = "Try again"; Say("The search didn't work: " + FeedClient.Friendly(e).Replace("The feed isn't", "The search isn't")); return; }
                if (shown != what || stop.IsCancellationRequested) return; int at = list.Children.IndexOf(ask); while (list.Children.Count > at) list.Children.RemoveAt(at);
                list.Children.Add(SettingsCaption("From Wikidata")); if (found.Count == 0) { Say("Nothing found. If you know the site's address, type that: News finds its feed."); return; }
                foreach (var s in found)
                {
                    var g = new Grid { MinHeight = 52, ColumnDefinitions = new ColumnDefinitions("*,Auto") }; var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 5, 12, 5) }; text.Children.Add(Ui.Text(s.Name, 15, Skin.Text, FontWeight.SemiBold));
                    var host = Uri.TryCreate(s.Address, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : ""; text.Children.Add(Ui.Text(s.What.Length > 0 ? s.What + " · " + host : host, 12, Skin.SubText)); g.Children.Add(text);
                    var b = new GlassButton(Glyph.Add, "Follow", glyphSize: 12) { MinWidth = 118, MinHeight = 36, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, "Follow " + s.Name); b.Click += () => done(s); Grid.SetColumn(b, 1); g.Children.Add(b); list.Children.Add(g);
                }
            }
            box.Box.TextChanged += (_, _) => { if (box.Text.Trim() != shown) Fill(); }; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (FeedAddresses.IsAddress(shown)) { again = shown; done(null); } else if (list.Children.OfType<GlassButton>().FirstOrDefault() is { IsEnabled: true } b) Go(More(shown, b)); } };
            Fill(); box.Loaded += (_, _) => box.Box.Focus(); return dock;
        }, 640);
        stop.Cancel();
        added.RemoveAll(f => S.Feed(f.Id) is null); if (added.Count > 0) { Toast(added.Count == 1 ? $"Following {added[0].DisplayName}" : $"Following {added.Count} new feeds"); Go(S.Refresh(added)); }
        if (pick is not null) await Subscribe(pick.Address, folder); else if (again is not null) await Subscribe(again, folder);
    }

    // ───────── the same on your other Macs ─────────

    /// <summary>Where iCloud Drive is, when it's on.</summary>
    static string? CloudDrive { get { var p = MacApp.Headless ? Path.Combine(Storage.UserFolder("iCloud"), "Drive") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Mobile Documents/com~apple~CloudDocs"); return Directory.Exists(p) ? p : null; } }

    async Task SyncSheet()
    {
        while (true)
        {
            var on = Cfg.SyncFolder; var options = new List<(string, string)>(); var acts = new List<string>(); void Add(string g, string t, string a) { options.Add((g, t)); acts.Add(a); }
            var cloud = CloudDrive; var there = cloud is null ? null : Path.Combine(cloud, "Arctolite News");
            if (on is not null) Add(Glyph.Refresh, "Sync now", "now"); if (there is not null && on != there) Add("sf:icloud", "Use iCloud Drive", "cloud"); Add(Glyph.Folder, on is null ? "Use another folder…" : "Change the folder…", "pick"); if (on is not null) Add("sf:minus.circle", "Stop syncing on this Mac", "stop");
            var now = on is null ? "News can keep your feeds and what you've read, starred and saved the same on all your Macs, through a folder they share: iCloud Drive, or a folder on a disk or server. Choose the same folder on each Mac." :
                (S.Sync.Problem is { } bad ? "It isn't working: " + bad : S.Sync.Last is { } last ? "In “" + Path.GetFileName(on) + "”. Last synced at " + TimeKit.Time(last) + "." : "In “" + Path.GetFileName(on) + "”.");
            int i = await Sheets.Pick("Same on all your Macs", options, now); if (i < 0) return;
            string? to = acts[i] switch { "cloud" => there, "pick" => await Pick.Folder(this, "Keep News in step through this folder"), _ => null };
            if (acts[i] == "stop") { S.Sync.Use(null); Toast("This Mac doesn't sync any more. Your feeds stay."); return; }
            if (acts[i] is "cloud" or "pick") { if (to is null) continue; try { await Task.Run(() => Directory.CreateDirectory(to)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("That folder can't be used: " + e.Message); continue; } S.Sync.Use(to); }
            Toast(await S.Sync.Run() ? "Synced. Choose the same folder in News on your other Macs." : "Couldn't sync: " + S.Sync.Problem); if (S.Sync.Problem is null) return;
        }
    }

    async Task Subscribe(string address, string? folder)
    {
        SetSubtitle("Looking for the feed…"); Uri? key = null; bool kept = false;
        if (FeedAddresses.Resolve(address) is var full && FeedKeys.Split(full, out key) is var clean && clean != full) address = clean;
        try
        {
            List<(string url, string title, ParsedFeed? feed)> found;
            while (true) try { found = await FeedClient.Discover(address); break; } catch (NeedsKeyException n) { if (!await AskKey(n.At, n.Refused)) { if (key is not null) FeedKeys.Drop(key); else FeedKeys.Drop(n.At); key = null; return; } key = n.At; address = n.At.AbsoluteUri; SetSubtitle("Looking for the feed…"); }
            var pick = found[0];
            if (found.Count > 1)
            {
                // Two feeds with the same name: their addresses tell them apart.
                string Label(string title, string url) { var name = FeedNames.Display(title, url); return found.Count(f => FeedNames.Display(f.title, f.url) == name) > 1 && Uri.TryCreate(url, UriKind.Absolute, out var u) ? name + "  ·  " + u.PathAndQuery : name; }
                int i = await Sheets.Pick("This site has more than one feed", found.Select(f => ("sf:dot.radiowaves.up.forward", Label(f.title, f.url))).ToList(), "Pick the one to follow.");
                if (i < 0) return;
                pick = found[i];
            }
            if (S.FindByUrl(pick.url) is { } existing) { Toast($"You already follow {existing.DisplayName}"); Select(ViewKind.Feed, existing.Id); return; }
            var feed = pick.feed;
            string? etag = null, mod = null;
            if (feed is null)
            {
                var r = await FeedClient.Fetch(pick.url, null, null);
                (feed, etag, mod) = (r.Feed, r.ETag, r.LastModified);
            }
            if (key is not null) { await Keep(key); kept = true; }
            var sub = S.Add(pick.url, feed?.Title is { Length: > 0 } t ? t : pick.title, folder, feed, etag, mod);
            Toast($"Following {sub.DisplayName}");
            Select(ViewKind.Feed, sub.Id);
        }
        catch (Exception ex) { Toast("Couldn't add it: " + FeedClient.Friendly(ex), "Try again", () => Go(AddSheet(address, folder))); }
        finally { OnRefreshState(); if (key is not null && !kept) FeedKeys.Drop(key); }
    }

    async Task PasteSheet()
    {
        var text = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Paste a list", "Paste with ⌘V: one website or feed address per line, or any text with links in it."));
            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220, Foreground = Skin.Text, CaretBrush = Skin.Text, Padding = new Thickness(10), FontFamily = Skin.UiFont, FontSize = Skin.Fs(14) };
            AutomationProperties.SetName(box, "Addresses");
            s.Children.Add(box);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Add All", accent: true);
            cancel.Click += () => done(null);
            go.Click += () => done(box.Text);
            s.Children.Add(SheetHost.Buttons(cancel, go));
            box.Loaded += (_, _) => box.Focus();
            return s;
        }, 620);
        if (string.IsNullOrWhiteSpace(text)) return;
        var urls = Opml.UrlsInText(text);
        if (urls.Count == 0) { Toast("No web addresses found in that text"); return; }
        int ok = 0, failed = 0, had = 0, finished = 0;
        using var gate = new SemaphoreSlim(4);
        // Each task resumes on the UI thread, so the counters and the store are only touched there.
        await Task.WhenAll(urls.Select(async url =>
        {
            await gate.WaitAsync();
            try
            {
                var pick = (await FeedClient.Discover(url))[0];
                var feed = pick.feed ?? (await FeedClient.Fetch(pick.url, null, null)).Feed;
                if (S.FindByUrl(pick.url) is null) { S.Add(pick.url, feed?.Title is { Length: > 0 } t ? t : pick.title, null, feed); ok++; } else had++;
            }
            catch (Exception e) { failed++; Log.Info("Pasted feed: " + e.Message); }
            finally
            {
                gate.Release();
                SetSubtitle($"Adding feeds… {++finished} of {urls.Count}");
            }
        }));
        OnRefreshState();
        Toast((ok == 1 ? "Added 1 feed" : $"Added {ok} feeds") + (had > 0 ? $"; {had} you already follow" : "") + (failed > 0 ? $"; {failed} didn't have a feed we could find" : ""));
    }

    /// <summary>A starter pack: a topic's first feeds, in a folder of their own.</summary>
    async Task FollowPack(PopularFeeds.Category pack)
    {
        var added = pack.Feeds.Take(PackSize).Where(f => S.FindByUrl(f.Url) is null).Select(f => S.Add(f.Url, f.Name, pack.Name, null)).ToList();
        if (added.Count == 0) return;
        Select(ViewKind.All, null);
        Toast($"Following {added.Count} feeds; getting their stories…");
        await S.Refresh(added);
    }

    /// <summary>
    /// Popular feeds by topic: click a feed to follow it (it goes in a folder named after the topic), again to
    /// unfollow. Stays open so several can be picked.
    /// </summary>
    async Task PopularSheet()
    {
        var added = new List<Subscription>();
        await Sheets.Show<bool?>(done =>
        {
            var dock = new DockPanel();
            var top = new StackPanel();
            top.Children.Add(SheetHost.Header("Popular feeds", "Click to follow, again to unfollow. Each topic gets its own folder."));
            var chips = new ChoiceChips(PopularFeeds.All.Select(c => c.Name).ToList(), 0) { Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(chips);
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            var buttons = SheetHost.Buttons(close);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            var list = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            var scroll = Kit.Scroller(list);
            dock.Children.Add(scroll);
            void Fill(int i)
            {
                list.Children.Clear();
                var cat = PopularFeeds.All[i];
                foreach (var feed in cat.Feeds) list.Children.Add(PopularRow(feed, cat.Name, added));
                scroll.ScrollToTop();
            }
            chips.SelectionChanged += Fill;
            Fill(0);
            return dock;
        }, 640);
        added.RemoveAll(f => S.Feed(f.Id) is null);
        if (added.Count == 0) return;
        Toast(added.Count == 1 ? $"Following {added[0].DisplayName}" : $"Following {added.Count} new feeds");
        await S.Refresh(added);
    }

    /// <summary>One feed in the popular list: name, what it is, and a follow / following button.</summary>
    Control PopularRow(PopularFeeds.Feed feed, string folder, List<Subscription> added)
    {
        var g = new Grid { MinHeight = 52 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 5, 12, 5) };
        text.Children.Add(Ui.Text(feed.Name, 15, Skin.Text, FontWeight.SemiBold));
        text.Children.Add(Ui.Text(feed.Blurb, 12, Skin.SubText));
        g.Children.Add(text);
        var button = new GlassButton(Glyph.Add, "Follow", glyphSize: 12) { MinWidth = 118, MinHeight = 34, VerticalAlignment = VerticalAlignment.Center, AccentGlowAllowed = false };
        Grid.SetColumn(button, 1);
        g.Children.Add(button);
        void Show()
        {
            bool on = S.FindByUrl(feed.Url) is not null;
            button.GlyphText = on ? Glyph.Check : Glyph.Add;
            button.Text = on ? "Following" : "Follow";
            button.SetForeground(on ? Unread : Skin.Text);
            AutomationProperties.SetName(button, (on ? "Unfollow " : "Follow ") + feed.Name);
        }
        button.Click += async () =>
        {
            if (S.FindByUrl(feed.Url) is { } existing)
            {
                // Starred and read-later stories go with the feed: ask first when there are any.
                if (S.ArticlesOf(existing.Id).Any(a => a.Starred || a.ReadLater)
                    && !await Sheets.Confirm("Unfollow " + existing.DisplayName + "?", "Its starred and read-later stories are removed too.", "Unfollow", danger: true)) return;
                S.Remove(existing);
                added.Remove(existing);
                if (_kind == ViewKind.Feed && _key == existing.Id) Select(ViewKind.All, null);
            }
            else added.Add(S.Add(feed.Url, feed.Name, folder, null));
            Show();
        };
        Show();
        return g;
    }

    // ───────── import and export ─────────

    static readonly string[] ImportExtensions = { ".opml", ".xml", ".rss", ".atom", ".json" };
    static bool IsImportable(string path) => ImportExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    async Task ImportOpml()
    {
        foreach (var f in await Pick.Files(this, "Import subscriptions or a feed", "Subscriptions and feeds", true, ImportExtensions)) await ImportFile(f);
    }

    /// <summary>Files opened from Finder, or dropped here.</summary>
    internal async void OpenFiles(IReadOnlyList<string> files)
    {
        var ok = files.Where(IsImportable).ToList();
        if (ok.Count == 0) { Toast("Drop an OPML file (.opml) or a saved feed (.xml, .rss, .atom)"); return; }
        foreach (var f in ok) await ImportFile(f);
    }

    /// <summary>
    /// Imports an OPML subscription list, or a single feed saved as a file: followed by its own address when it
    /// names one, otherwise its stories are shown as a local feed.
    /// </summary>
    async Task ImportFile(string path)
    {
        NewsImport import;
        try
        {
            if (new FileInfo(path).Length > 20 * 1024 * 1024) { Toast("That file is too big to import"); return; }
            import = await Task.Run(async () => Opml.ReadImport(FeedClient.Decode(await File.ReadAllBytesAsync(path), null)));
        }
        catch (Exception ex) { Toast("Couldn't import " + Path.GetFileName(path) + ": " + ex.Message); return; }
        if (import.LocalFeed is { } local)
        {
            int count = local.Items.Count;
            var sub = S.AddLocal(Path.GetFileName(path), local);
            Toast($"Imported {(count == 1 ? "1 story" : count.ToString("N0") + " stories")} from {sub.DisplayName} (a saved feed with no web address, so it won't update)");
            Select(ViewKind.Feed, sub.Id);
            return;
        }
        var added = import.Feeds.Where(f => S.FindByUrl(f.Url) is null).Select(f => S.Add(f.Url, f.Title, f.Folder, null)).ToList();
        if (added.Count == 0) { Toast(import.Feeds.Count == 0 ? "That file has no feeds in it" : import.Feeds.Count == 1 ? "You already follow this feed" : "You already follow all of these"); return; }
        Toast(added.Count == 1 ? $"Following {added[0].DisplayName}; getting its stories…" : $"Imported {added.Count} feeds; getting their stories…");
        if (added.Count == 1) Select(ViewKind.Feed, added[0].Id); else Select(ViewKind.All, null);
        await S.Refresh(added);
    }

    /// <summary>Dropped on the window: files are imported, a link or an address opens Add feeds.</summary>
    void SetupDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) => { e.DragEffects = Sheets.IsOpen ? DragDropEffects.None : DragDropEffects.Copy; e.Handled = true; });
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            if (Sheets.IsOpen) return;
            e.Handled = true;
            if (e.DataTransfer.TryGetFiles() is { Length: > 0 } files) OpenFiles(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
            else if (e.DataTransfer.TryGetText() is { } text && Opml.UrlsInText(text) is [var url, ..]) Go(AddSheet(url));
        });
    }

    async Task ExportOpml()
    {
        // Feeds imported from a file have no address to follow, so they aren't exported.
        var feeds = S.Feeds.Where(f => !f.IsLocal).ToList();
        if (feeds.Count == 0) { Toast("You don't follow any feeds yet"); return; }
        if (await Pick.Save(this, "Export subscriptions", "Arctolite News subscriptions.opml", "opml") is not { } to) return;
        try
        {
            await File.WriteAllTextAsync(to, Opml.Write(feeds.Select(f => new OpmlFeed(f.Url, f.DisplayName, f.SiteUrl, f.Folder))));
            Toast(feeds.Count == 1 ? "Exported 1 feed" : $"Exported {feeds.Count} feeds", "Show in Finder", () => Mac.Reveal(to));
        }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    // ───────── feed and folder menus ─────────

    void FeedMenu(Subscription f) => ShowMenu(new List<MenuItemSpec>
    {
        new("sf:checkmark.circle", "Mark all as read", () => { foreach (var a in S.ArticlesOf(f.Id)) a.Read = true; S.Touch(f.Id); }),
        new(Glyph.Refresh, "Refresh", () => Go(S.Refresh([f])), !f.IsLocal),
        new("sf:pencil", "Rename…", () => Go(RenameFeed(f))),
        new(Glyph.Folder, "Move to folder…", () => Go(MoveFeed(f))),
        new(f.ReaderByDefault ? Glyph.Check : "sf:doc.plaintext", "Always open in reader view", () => { f.ReaderByDefault = !f.ReaderByDefault; S.Touch(feeds: true); }, Hint: "for short feeds"),
        new(Cfg.Quiet.Contains(f.Id) ? "sf:bell" : "sf:bell.slash", Cfg.Quiet.Contains(f.Id) ? "Tell me about its new stories" : "No notifications for this feed", () => { if (!Cfg.Quiet.Remove(f.Id)) Cfg.Quiet.Add(f.Id); S.MarkDirty(settings: true); }, Cfg.Notify && !f.IsLocal),
        new("sf:key", "Name and password…", () => Go(ChangeKey(f)), MayNeedKey(f)),
        new("sf:safari", "Open website", () => Mac.OpenUrl(f.SiteUrl ?? f.Url), IsWeb(f.SiteUrl ?? f.Url)),
        new(Glyph.Copy, "Copy feed address", () => { Go(Ui.Copy(this, f.Url)); Toast("Feed address copied"); }, !f.IsLocal),
        new("-", "-", null),
        new("sf:minus.circle", "Unfollow…", () => Go(Unfollow(f)), Danger: true),
    }, null, f.DisplayName + (f.Error is not null ? " — " + f.Error : f.LastChecked is { } t && !f.IsLocal ? ", checked " + (t.LocalDateTime.Date == DateTime.Today ? "at " + TimeKit.Time(t.LocalDateTime) : t.LocalDateTime.ToString("d MMM")) : ""));

    async Task Unfollow(Subscription f)
    {
        if (!await Sheets.Confirm("Unfollow " + f.DisplayName + "?", "Its stories are removed too (starred ones included).", "Unfollow", danger: true)) return;
        S.Remove(f);
        if (_kind == ViewKind.Feed && _key == f.Id) Select(ViewKind.All, null);
        Toast("Unfollowed " + f.DisplayName);
    }

    async Task RenameFeed(Subscription f)
    {
        var name = await Sheets.Prompt("Rename feed", "Name", f.DisplayName);
        if (string.IsNullOrWhiteSpace(name)) return;
        f.Title = name.Trim();
        S.Touch(feeds: true);
    }

    async Task MoveFeed(Subscription f)
    {
        var folders = S.FolderNames.ToList();
        var options = new List<(string, string)> { (Glyph.Add, "New folder…"), (Glyph.Close, "No folder") };
        options.AddRange(folders.Select(x => (Glyph.Folder, x)));
        int i = await Sheets.Pick("Move " + f.DisplayName, options);
        if (i < 0) return;
        var target = i == 0 ? (await Sheets.Prompt("New folder", "Folder name", ""))?.Trim() : i == 1 ? null : folders[i - 2];
        if (i == 0 && string.IsNullOrEmpty(target)) return;
        f.Folder = target;
        S.Touch(feeds: true);
    }

    void FolderMenu(string folder)
    {
        var feeds = InFolder(folder).ToList();
        ShowMenu(new List<MenuItemSpec>
        {
            new("sf:checkmark.circle", "Mark all as read", () => { foreach (var f in feeds) { foreach (var a in S.ArticlesOf(f.Id)) a.Read = true; S.MarkDirty(f.Id); } S.Touch(); }),
            new(Glyph.Refresh, "Refresh", () => Go(S.Refresh(feeds)), feeds.Any(f => !f.IsLocal)),
            new("sf:pencil", "Rename folder…", () => Go(RenameFolder(folder))),
            new(Glyph.Add, "Add a feed here…", () => Go(AddSheet(folder: folder))),
            new("-", "-", null),
            new("sf:folder.badge.minus", "Delete folder (keep its feeds)", () =>
            {
                foreach (var f in feeds) f.Folder = null;
                Cfg.Folders.RemoveAll(x => string.Equals(x, folder, StringComparison.CurrentCultureIgnoreCase));
                S.Touch(feeds: true, settings: true);
                if (_kind == ViewKind.Folder && _key == folder) Select(ViewKind.All, null);
            }, Danger: true),
        }, null, folder);
    }

    async Task RenameFolder(string folder)
    {
        var name = (await Sheets.Prompt("Rename folder", "Folder name", folder))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        foreach (var f in InFolder(folder).ToList()) f.Folder = name;
        for (int i = 0; i < Cfg.Folders.Count; i++) if (string.Equals(Cfg.Folders[i], folder, StringComparison.CurrentCultureIgnoreCase)) Cfg.Folders[i] = name;
        if (Cfg.Collapsed.Remove(folder)) Cfg.Collapsed.Add(name);
        if (_kind == ViewKind.Folder && _key == folder) _key = name;
        S.Touch(feeds: true, settings: true);
    }

    async Task NewFolder()
    {
        var name = (await Sheets.Prompt("New folder", "Folder name", ""))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (!S.FolderNames.Contains(name, StringComparer.CurrentCultureIgnoreCase)) Cfg.Folders.Add(name);
        S.Touch(settings: true);
    }

    // ───────── more: settings and rules ─────────

    void MoreMenu(Control? anchor) => ShowMenu(new List<MenuItemSpec>
    {
        new(Cfg.Compact ? "sf:square.grid.2x2" : "sf:list.bullet", Cfg.Compact ? "Show as cards" : "Show as a compact list", () => SetCardSize(Cfg.Compact ? CardSizes.Index(false, Cfg.CardSize) : 0, toast: false)),
        new(Cfg.Beside ? Glyph.Check : "sf:rectangle.split.2x1", "List and story side by side", () => SetBeside(!Cfg.Beside)),
        new("sf:arrow.up.arrow.down", Cfg.OldestFirst ? "Newest first" : "Oldest first", () => { Cfg.OldestFirst = !Cfg.OldestFirst; S.MarkDirty(settings: true); RenderList(toTop: true); }),
        new("sf:line.3.horizontal.decrease", "Filters and rules…", () => Go(RulesSheet())),
        new("sf:folder.badge.plus", "New folder…", () => Go(NewFolder())),
        new("-", "-", null),
        new("sf:square.and.arrow.down", "Import OPML or feed file…", () => Go(ImportOpml()), Hint: "⌘O"),
        new("sf:square.and.arrow.up", "Export OPML…", () => Go(ExportOpml()), S.Feeds.Any(f => !f.IsLocal)),
        new("sf:checklist", "Popular feeds…", () => Go(PopularSheet())),
        new("sf:arrow.triangle.2.circlepath", "Same on all your Macs…", () => Go(SyncSheet())),
        new("-", "-", null),
        new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
    }, anchor);

    internal async void ShowSettings()
    {
        await SettingsSheet(Cfg.Look, l => { Cfg.Look = l; S.MarkDirty(settings: true); }, s =>
        {
            void Switch(string title, string detail, bool on, Action<bool> set) => s.Children.Add(SwitchRow(title, detail, on, v => { set(v); S.MarkDirty(settings: true); }));
            void Chips(string[] names, int now, Action<int> set) { var c = new ChoiceChips(names, now); c.SelectionChanged += i => { set(i); S.MarkDirty(settings: true); }; s.Children.Add(c); }
            void Note(string t) { var n = Ui.Text(t, 12, Skin.SubText, wrap: true); n.Margin = new Thickness(0, 4, 0, 0); s.Children.Add(n); }
            s.Children.Add(SettingsCaption("Layout"));
            Chips(CardSizes.All.Select(c => c.List ? "Compact list" : c.Name).ToArray(), SizeIndex, i => SetCardSize(i, toast: false));
            Note("Or pinch the stories on a trackpad, or hold ⌘ and scroll.");
            Switch("List and story side by side", "In a wide window the story opens beside the list instead of over it.", Cfg.Beside, SetBeside);
            s.Children.Add(SettingsCaption("New stories"));
            Switch("Check when News opens", "", Cfg.RefreshAtStart, v => Cfg.RefreshAtStart = v);
            int[] mins = [0, 15, 30, 60, 180];
            var every = Ui.Text("Also check while News is open", 14); every.Margin = new Thickness(0, 12, 0, 2); s.Children.Add(every);
            Chips(["Never", "15 min", "30 min", "1 hour", "3 hours"], Math.Max(0, Array.IndexOf(mins, Cfg.Every)), i => { Cfg.CheckEvery = mins[i]; PlanRefresh(); });
            Switch("Keep checking when the window is hidden", "Otherwise News waits until you can see it again.", Cfg.RefreshHidden, v => { Cfg.RefreshHidden = v; PlanRefresh(); });
            Switch("Tell me about new stories", "A notification when a check finds some while you're in another app.", Cfg.Notify, v => Cfg.Notify = v);
            Switch("Unread stories on the Dock icon", "", Cfg.DockCount, v => { Cfg.DockCount = v; RenderSidebar(); });
            s.Children.Add(SettingsCaption("Open stories in"));
            Chips(["News", "Your browser"], Cfg.OpenInBrowser ? 1 : 0, i => Cfg.OpenInBrowser = i == 1);
            s.Children.Add(SettingsCaption("Reading"));
            Switch("Mark as read when opened", "", Cfg.MarkReadOnOpen, v => Cfg.MarkReadOnOpen = v);
            Switch("Mark as read when scrolled past", "Stories that scroll off the top of the list count as read.", Cfg.MarkReadOnScroll, v => { Cfg.MarkReadOnScroll = v; _seen = _list.TopIndex; });
            Switch("Only unread in feeds and folders", "", Cfg.UnreadOnly, v => { Cfg.UnreadOnly = v; RenderList(); });
            Switch("Oldest first", "", Cfg.OldestFirst, v => { Cfg.OldestFirst = v; RenderList(toTop: true); });
            s.Children.Add(SettingsCaption("How stories look")); LookRows(s);
        });
        if (_open is not null) Go(ShowArticle(_open, keepPlace: true));
    }

    async Task RulesSheet()
    {
        while (true)
        {
            var options = Cfg.Rules.Select(r => ("sf:line.3.horizontal.decrease", r.Describe() + (r.FeedId is { } fid ? $" (only {S.Feed(fid)?.DisplayName ?? "a removed feed"})" : ""))).ToList();
            options.Insert(0, (Glyph.Add, "Add a rule…"));
            int i = await Sheets.Pick("Filters and rules", options, Cfg.Rules.Count == 0 ? "Hide, mark read or star stories that mention a word." : "Click a rule to remove it.");
            if (i < 0) return;
            if (i == 0) { await AddRuleSheet(null); continue; }
            var rule = Cfg.Rules[i - 1];
            if (await Sheets.Confirm("Remove this rule?", rule.Describe(), "Remove", danger: true))
            {
                Cfg.Rules.Remove(rule);
                S.Touch(settings: true);
            }
        }
    }

    async Task AddRuleSheet(string? feedId)
    {
        var rule = await Sheets.Show<NewsRule?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("New rule", feedId is null ? "Applies to every feed." : "Only for " + (S.Feed(feedId)?.DisplayName ?? "this feed") + "."));
            var word = new GlassTextBox("Word or phrase", "", 16);
            s.Children.Add(word);
            s.Children.Add(SettingsCaption("Look in"));
            var field = new ChoiceChips(["Title and text", "Title only", "Author"], 0);
            s.Children.Add(field);
            s.Children.Add(SettingsCaption("Then"));
            var act = new ChoiceChips(["Hide the story", "Mark it read", "Star it"], 0);
            s.Children.Add(act);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Add Rule", accent: true);
            cancel.Click += () => done(null);
            void Submit() { if (word.Text.Trim().Length == 0) word.Box.Focus(); else done(new NewsRule { Keyword = word.Text.Trim(), Field = (RuleField)field.Selected, Action = (RuleAction)act.Selected, FeedId = feedId }); }
            go.Click += Submit;
            word.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
            s.Children.Add(SheetHost.Buttons(cancel, go));
            word.Loaded += (_, _) => word.Box.Focus();
            return s;
        }, 560);
        if (rule is null) return;
        Cfg.Rules.Add(rule);
        // Mark-read and star rules also apply to what's already here.
        if (rule.Action != RuleAction.Hide)
            foreach (var a in S.AllArticles.Where(rule.Matches).ToList())
            {
                if (rule.Action == RuleAction.MarkRead) a.Read = true; else a.Starred = true;
                S.MarkDirty(a.FeedId);
            }
        S.Touch(settings: true);
        Toast("Rule added: " + rule.Describe());
    }
}
