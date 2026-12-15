using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;
using SearchHit = Arctolite.Core.Apps.Bible.SearchHit;

namespace Arctolite.UI.Apps.Bible;

/// <summary>The Today, Plans, Search and Notes pages, and the share picture.</summary>
public sealed partial class BibleWindow
{
    // ───────── Today ─────────

    FrameworkElement TodayPage()
    {
        var root = new StackPanel { MaxWidth = 820 };
        var now = DateTime.Now;
        var greet = Text((now.Hour < 12 ? "Good morning" : now.Hour < 18 ? "Good afternoon" : "Good evening") + " · " + now.ToString("dddd d MMMM", CultureInfo.CurrentCulture), 15, sub: true);
        greet.Margin = new Thickness(4, 0, 0, 12);
        root.Children.Add(greet);
        root.Children.Add(VerseOfTheDayCard(DateOnly.FromDateTime(now)));

        var t = BibleApp.Current;
        if (t is not null)
        {
            var cont = new Grid();
            cont.ColumnDefinitions.Add(new ColumnDefinition());
            cont.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(Text($"{BibleBooks.Get(S.Book).Name} {S.Chapter}", 20, weight: FontWeights.SemiBold));
            info.Children.Add(Text(t.Name, 14, sub: true));
            cont.Children.Add(info);
            var go = new GlassButton(G.Book, "Read", accent: true);
            go.Click += () => { _planContext = null; ShowTab(1); };
            Grid.SetColumn(go, 1);
            cont.Children.Add(go);
            root.Children.Add(Section("Continue reading", cont));
        }
        else root.Children.Add(Section("Get started", NeedTranslationInline()));

        var active = L.Plans.Where(p => ReadingPlans.Get(p.PlanId) is { } plan && !p.Finished(plan.Length)).ToList();
        if (active.Count > 0)
        {
            var list = new StackPanel();
            foreach (var p in active) list.Children.Add(PlanTodayRow(p, ReadingPlans.Get(p.PlanId)!));
            root.Children.Add(Section("Your plans", list));
        }
        else
        {
            var s = new StackPanel();
            s.Children.Add(Text("Read through the Bible in a year, the New Testament in 90 days, or Psalms and Proverbs in a month, with a daily reminder.", 15, sub: true, wrap: true));
            var b = new GlassButton("", "See reading plans") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            b.Click += () => ShowTab(2);
            s.Children.Add(b);
            root.Children.Add(Section("Reading plans", s));
        }
        return Scroller(root);
    }

    FrameworkElement NeedTranslationInline()
    {
        var s = new StackPanel();
        s.Children.Add(Text("Download a translation to read: it takes a few seconds and then works offline.", 15, sub: true, wrap: true));
        var b = new GlassButton(G.Import, "Choose a translation", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        b.Click += () => _ = ManageTranslations(firstRun: true);
        s.Children.Add(b);
        return s;
    }

    /// <summary>The Verse of the Day on a coloured card, with Read, Picture, Copy and Listen.</summary>
    FrameworkElement VerseOfTheDayCard(DateOnly date)
    {
        var r = VerseOfTheDay.For(date);
        var t = BibleApp.Current;
        var verses = BibleApp.Text(t?.Id)?.Passage(r) ?? new List<Verse>();
        var text = verses.Count > 0 ? string.Join(" ", verses.Select(v => v.Text)) : "Download a translation to read today's verse.";
        var (c1, c2, fg) = CardStyles[0];
        var s = new StackPanel();
        var cap = Ui.Text("VERSE OF THE DAY", 13, new SolidColorBrush(Color.FromArgb(0xC8, fg.Color.R, fg.Color.G, fg.Color.B)), FontWeights.SemiBold);
        s.Children.Add(cap);
        var body = Ui.Text(text, 24, fg, wrap: true);
        body.FontFamily = ScriptureFont;
        body.LineHeight = 34;
        body.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        body.Margin = new Thickness(0, 14, 0, 14);
        s.Children.Add(body);
        s.Children.Add(Ui.Text(r + (t is not null ? " · " + t.Abbreviation : ""), 17, fg, FontWeights.SemiBold));
        var row = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        GlassButton B(string glyph, string label, Action act)
        {
            var b = new GlassButton(glyph, label) { Margin = new Thickness(0, 0, 10, 6) };
            b.SetRest(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
            b.SetForeground(fg);
            b.Click += act;
            return b;
        }
        row.Children.Add(B(G.Book, "Read", () => GoTo(new BibleReference(r.Book, r.Chapter, r.Verse, r.EndChapter, r.EndVerse))));
        if (verses.Count > 0)
        {
            row.Children.Add(B(G.Picture, "Picture", () => _ = ShareImage(verses, r)));
            row.Children.Add(B(G.Copy, "Copy", () =>
            {
                try { Clipboard.SetText(BibleLibrary.CopyText(verses, t!.Abbreviation, false)); Toast("Copied"); }
                catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
            }));
        }
        s.Children.Add(row);
        var card = new Border
        {
            Child = s, CornerRadius = new CornerRadius(26), Padding = new Thickness(26, 22, 26, 18), Margin = new Thickness(0, 0, 0, 16),
            Background = new LinearGradientBrush(c1, c2, 35),
        };
        AutomationProperties.SetName(card, "Verse of the day: " + r);
        return card;
    }

    FrameworkElement PlanTodayRow(PlanProgress p, ReadingPlan plan)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        int day = p.NextDay(plan.Length);
        int behind = p.Behind(today, plan.Length);
        var g = new Grid { Margin = new Thickness(0, 4, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel();
        info.Children.Add(Text(plan.Name, 17, weight: FontWeights.SemiBold));
        info.Children.Add(Text($"Day {day}: {plan.Days[day - 1].Title}", 15, wrap: true));
        info.Children.Add(Text($"{p.Fraction(plan.Length) * 100:0}% done" + (behind > 0 ? $" · {behind} day{(behind == 1 ? "" : "s")} behind" : " · on track"), 13, sub: true));
        info.Children.Add(ProgressBar(p.Fraction(plan.Length)));
        g.Children.Add(info);
        var read = new GlassButton(G.Book, "Read", accent: true) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        read.Click += () => ReadPlanDay(plan, day);
        Grid.SetColumn(read, 1);
        g.Children.Add(read);
        return g;
    }

    FrameworkElement ProgressBar(double fraction)
    {
        var track = new Grid { Height = 6, Margin = new Thickness(0, 8, 0, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = P.Line });
        var fill = new Border { CornerRadius = new CornerRadius(3), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, e) => fill.Width = Math.Max(fraction > 0 ? 6 : 0, e.NewSize.Width * Math.Clamp(fraction, 0, 1));
        track.Children.Add(fill);
        return track;
    }

    // ───────── Plans ─────────

    string? _openPlan;

    /// <summary>Opens a plan's page (from a reminder notification, for example).</summary>
    public void ShowPlan(string planId)
    {
        _openPlan = ReadingPlans.Get(planId) is not null ? planId : null;
        ShowTab(2);
    }

    FrameworkElement PlansPage()
    {
        if (_openPlan is { } id && ReadingPlans.Get(id) is { } open) return PlanPage(open);
        var root = new StackPanel { MaxWidth = 820 };
        foreach (var plan in ReadingPlans.All)
        {
            var p = L.Plan(plan.Id);
            var s = new StackPanel();
            s.Children.Add(Text(plan.Name, 20, weight: FontWeights.SemiBold));
            var d = Text(plan.Description, 15, sub: true, wrap: true);
            d.Margin = new Thickness(0, 4, 0, 10);
            s.Children.Add(d);
            if (p is not null)
            {
                s.Children.Add(Text(p.Finished(plan.Length) ? "Finished. Well done!" : $"Day {p.NextDay(plan.Length)} of {plan.Length} · {p.Fraction(plan.Length) * 100:0}% done · started {p.Start.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}", 14));
                s.Children.Add(ProgressBar(p.Fraction(plan.Length)));
            }
            var b = new GlassButton(p is null ? Glyph.Add : G.Book, p is null ? "Start" : "Open", accent: p is null) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
            var pl = plan;
            b.Click += () => { if (L.Plan(pl.Id) is null) _ = StartPlan(pl); else ShowPlan(pl.Id); };
            s.Children.Add(b);
            var card = Card(s, 20, new Thickness(20, 18, 20, 18));
            card.Margin = new Thickness(0, 0, 0, 14);
            root.Children.Add(card);
        }
        return Scroller(root);
    }

    async Task StartPlan(ReadingPlan plan)
    {
        var start = DateOnly.FromDateTime(DateTime.Now);
        TimeOnly? reminder = new TimeOnly(7, 30);
        var ok = await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Start " + plan.Name, plan.Description));
            var remind = new ToggleSwitch(true);
            var time = new GlassButton(null, TimeKit.Time(reminder!.Value.ToTimeSpan()));
            time.Click += async () =>
            {
                if (await TimeKit.PickTime(Sheets, (reminder ?? new TimeOnly(7, 30)).ToTimeSpan(), "Reminder") is { } ts)
                {
                    reminder = TimeOnly.FromTimeSpan(ts);
                    time.Text = TimeKit.Time(ts);
                    remind.IsOn = true;
                }
            };
            remind.Toggled += on => { time.IsEnabled = on; };
            s.Children.Add(TimeKit.Group(TimeKit.Row("Daily reminder", remind), TimeKit.Row("At", time)));
            s.Children.Add(Ui.Text("The reminder is a Windows notification, so it comes even when Arctolite Bible is closed.", 13, Theme.SubText, wrap: true));
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var go = new GlassButton(null, "Start Today", accent: true);
            go.Click += () => { if (!remind.IsOn) reminder = null; done(true); };
            s.Children.Add(SheetHost.Buttons(cancel, go));
            return s;
        }, 540);
        if (!ok) return;
        L.Plans.RemoveAll(x => x.PlanId == plan.Id);
        L.Plans.Add(new PlanProgress { PlanId = plan.Id, Start = start, Reminder = reminder });
        BibleApp.SaveLibrary();
        BibleApp.RescheduleReminders();
        ShowPlan(plan.Id);
    }

    FrameworkElement PlanPage(ReadingPlan plan)
    {
        var back = IconButton(Glyph.Back, "All plans", () => { _openPlan = null; ShowTab(2); });
        back.Margin = new Thickness(-10, 0, 8, 0);
        Leading.Children.Add(back);
        TitleText.Text = plan.Name;
        var p = L.Plan(plan.Id);
        var root = new StackPanel { MaxWidth = 820 };
        if (p is null)
        {
            var start = new GlassButton(Glyph.Add, "Start this plan", accent: true) { HorizontalAlignment = HorizontalAlignment.Left };
            start.Click += () => _ = StartPlan(plan);
            root.Children.Add(Section(plan.Name, new StackPanel { Children = { Text(plan.Description, 15, sub: true, wrap: true), start } }));
            return Scroller(root);
        }
        var today = DateOnly.FromDateTime(DateTime.Now);
        int scheduled = p.ScheduledDay(today, plan.Length);
        int next = p.NextDay(plan.Length);

        var head = new StackPanel();
        head.Children.Add(Text(p.Finished(plan.Length) ? "Plan complete" : $"Day {next} of {plan.Length}", 22, weight: FontWeights.SemiBold));
        int behind = p.Behind(today, plan.Length);
        head.Children.Add(Text($"{p.Fraction(plan.Length) * 100:0}% done · " + (behind > 0 ? $"{behind} day{(behind == 1 ? "" : "s")} behind" : "on track"), 15, sub: true));
        head.Children.Add(ProgressBar(p.Fraction(plan.Length)));
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (!p.Finished(plan.Length))
        {
            var read = new GlassButton(G.Book, $"Read day {next}", accent: true) { Margin = new Thickness(0, 0, 10, 8) };
            read.Click += () => ReadPlanDay(plan, next);
            buttons.Children.Add(read);
        }
        var remind = new GlassButton("", p.Reminder is { } rt ? "Reminder " + TimeKit.Time(rt.ToTimeSpan()) : "No reminder") { Margin = new Thickness(0, 0, 10, 8) };
        remind.Click += async () =>
        {
            int i = await Sheets.Pick("Daily reminder", new List<(string, string)> { ("", p.Reminder is null ? "Turn on…" : "Change time…"), ("", "Turn off") });
            if (i == 0 && await TimeKit.PickTime(Sheets, (p.Reminder ?? new TimeOnly(7, 30)).ToTimeSpan(), "Reminder") is { } ts) p.Reminder = TimeOnly.FromTimeSpan(ts);
            else if (i == 1) p.Reminder = null;
            else return;
            BibleApp.SaveLibrary();
            BibleApp.RescheduleReminders();
        };
        buttons.Children.Add(remind);
        var restart = new GlassButton(Glyph.Refresh, "Restart") { Margin = new Thickness(0, 0, 10, 8) };
        restart.Click += async () =>
        {
            if (!await Sheets.Confirm("Restart " + plan.Name + "?", "Your ticks are cleared and day 1 is today.", "Restart")) return;
            p.Done.Clear();
            p.Start = DateOnly.FromDateTime(DateTime.Now);
            BibleApp.SaveLibrary();
            BibleApp.RescheduleReminders();
        };
        buttons.Children.Add(restart);
        var stop = new GlassButton(Glyph.Delete, "Stop plan", danger: true) { Margin = new Thickness(0, 0, 10, 8) };
        stop.Click += async () =>
        {
            if (!await Sheets.Confirm("Stop " + plan.Name + "?", "Its progress and reminders are removed.", "Stop", danger: true)) return;
            L.Plans.Remove(p);
            _openPlan = null;
            BibleApp.SaveLibrary();
            BibleApp.RescheduleReminders();
        };
        buttons.Children.Add(stop);
        head.Children.Add(buttons);
        root.Children.Add(Section("Progress", head));

        var days = new StackPanel();
        FrameworkElement? scrollTarget = null;
        foreach (var d in plan.Days)
        {
            bool done = p.Done.Contains(d.Day);
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 56 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var check = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = done ? Accent : Brushes.Transparent, BorderBrush = done ? Accent : P.SubText, BorderThickness = new Thickness(2),
                Child = done ? Ui.Icon(Glyph.Check, 14, Brushes.White) : null,
            };
            AutomationProperties.SetName(check, $"Day {d.Day} {(done ? "read" : "not read")}");
            int dayNo = d.Day;
            Kit.Pressable(check, () => { p.Toggle(dayNo); BibleApp.SaveLibrary(); BibleApp.RescheduleReminders(); });
            row.Children.Add(check);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var date = p.Start.AddDays(d.Day - 1);
            info.Children.Add(Text($"Day {d.Day} · {date.ToString("ddd d MMM", CultureInfo.CurrentCulture)}" + (d.Day == scheduled ? " · today" : ""), 13, sub: true, weight: d.Day == scheduled ? FontWeights.Bold : FontWeights.Normal));
            info.Children.Add(Text(d.Title, 16, wrap: true));
            var open = new Border { Child = info, Background = Brushes.Transparent, Padding = new Thickness(0, 6, 0, 6) };
            AutomationProperties.SetName(open, $"Read day {d.Day}: {d.Title}");
            var pl = plan;
            Kit.Pressable(open, () => ReadPlanDay(pl, dayNo), pressed: P.CardHover);
            Grid.SetColumn(open, 1);
            row.Children.Add(open);
            days.Children.Add(row);
            if (d.Day == Math.Max(1, Math.Min(next, scheduled) - 1)) scrollTarget = row;
        }
        root.Children.Add(Section("Days", days));
        var sv = Scroller(root);
        if (scrollTarget is not null) sv.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            try { sv.ScrollToVerticalOffset(Math.Max(0, scrollTarget.TranslatePoint(new Point(0, 0), root).Y - 40)); } catch (InvalidOperationException) { }
        });
        return sv;
    }

    // ───────── Search ─────────

    string _searchText = "";
    int _searchScope; // 0 all, 1 OT, 2 NT, 3 book
    int _searchBook = 43;
    DispatcherTimer? _searchTimer;
    int _searchRun;

    FrameworkElement SearchPage()
    {
        var t = BibleApp.Current;
        var text = BibleApp.Text(t?.Id);
        if (t is null || text is null) return NeedTranslation();
        SetSubtitle(t.Name);
        var root = new Grid { Margin = new Thickness(20, 4, 20, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        var top = new StackPanel { MaxWidth = 820 };
        var box = new GlassTextBox("Search words or a passage (John 3:16)", _searchText, 18);
        top.Children.Add(box);
        var seg = Kit.Segmented(P, new[] { "All", "Old Testament", "New Testament", _searchScope == 3 ? BibleBooks.Get(_searchBook).Name : "Book…" }, _searchScope, async i =>
        {
            if (i == 3)
            {
                int b = await Sheets.Pick("Search in", BibleBooks.All.Select(x => (x.Number == _searchBook ? Glyph.Check : "", x.Name)).ToList());
                if (b < 0) { ShowTab(3); return; }
                _searchBook = b + 1;
            }
            _searchScope = i;
            ShowTab(3);
        });
        seg.Margin = new Thickness(0, 12, 0, 10);
        top.Children.Add(seg);
        root.Children.Add(top);
        var results = new StackPanel { MaxWidth = 820 };
        var sv = Kit.Scroller(results);
        sv.Padding = new Thickness(0, 0, 0, 24);
        Grid.SetRow(sv, 1);
        root.Children.Add(sv);

        void Run()
        {
            var q = box.Text.Trim();
            _searchText = box.Text;
            int run = ++_searchRun;
            results.Children.Clear();
            if (q.Length == 0)
            {
                var hint = Text("Search every verse of the " + t.Abbreviation + ": all the words must appear (any order); put \"quotes\" around a phrase. Accents don't matter.", 15, sub: true, wrap: true);
                hint.Margin = new Thickness(4, 10, 4, 0);
                results.Children.Add(hint);
                return;
            }
            if (BibleReference.Parse(q) is { } r)
            {
                var go = new GlassButton(G.Book, "Go to " + r, accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 12) };
                go.Click += () => GoTo(r);
                results.Children.Add(go);
            }
            var scope = _searchScope switch { 1 => SearchScope.OldTestament, 2 => SearchScope.NewTestament, 3 => SearchScope.Book(_searchBook), _ => SearchScope.Everything };
            Task.Run(() => text.Search(q, scope, 300)).ContinueWith(task => Dispatcher.BeginInvoke(() =>
            {
                if (run != _searchRun || task.IsFaulted) return;
                var (hits, total) = task.Result;
                var count = Text(total == 0 ? "No verses found." : total > hits.Count ? $"{total:N0} verses · showing the first {hits.Count}" : $"{total:N0} verse{(total == 1 ? "" : "s")}", 14, sub: true);
                count.Margin = new Thickness(4, 0, 0, 10);
                results.Children.Add(count);
                foreach (var h in hits) results.Children.Add(SearchRow(h));
            }));
        }
        _searchTimer?.Stop();
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); Run(); };
        box.Box.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        box.Box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            _searchTimer.Stop();
            if (BibleReference.Parse(box.Text) is { } r && Keyboard.Modifiers == ModifierKeys.None && box.Text.Any(char.IsDigit)) GoTo(r);
            else Run();
        };
        box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Box.Text.Length; };
        Run();
        return root;
    }

    FrameworkElement SearchRow(SearchHit h)
    {
        var s = new StackPanel();
        s.Children.Add(Ui.Text(h.Verse.Reference.ToString(), 14, Accent, FontWeights.SemiBold));
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = ScriptureFont, FontSize = 17, Foreground = P.Text, Margin = new Thickness(0, 4, 0, 0) };
        var parts = h.Marked.Split('\u0002');
        tb.Inlines.Add(new Run(parts[0]));
        foreach (var part in parts.Skip(1))
        {
            int end = part.IndexOf('\u0003');
            if (end < 0) { tb.Inlines.Add(new Run(part)); continue; }
            tb.Inlines.Add(new Run(part[..end]) { FontWeight = FontWeights.Bold, Foreground = P.AccentInk });
            tb.Inlines.Add(new Run(part[(end + 1)..]));
        }
        s.Children.Add(tb);
        var b = new Border { Child = s, Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(16), Background = P.Card, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(b, h.Verse.Reference + ": " + h.Verse.Text);
        var r = h.Verse.Reference;
        Kit.Pressable(b, () => GoTo(r), pressed: P.CardHover);
        return b;
    }

    // ───────── Notes ─────────

    int _notesTab;

    FrameworkElement NotesPage()
    {
        AddAction(G.Save, "Export notes as Markdown", ExportNotes);
        var root = new StackPanel { MaxWidth = 820 };
        var seg = Kit.Segmented(P, new[] { $"Highlights ({L.Highlights.Count})", $"Notes ({L.Notes.Count})", $"Bookmarks ({L.Bookmarks.Count})" }, _notesTab, i => { _notesTab = i; ShowTab(4); });
        seg.Margin = new Thickness(0, 0, 0, 16);
        root.Children.Add(seg);
        var text = BibleApp.Text(BibleApp.Current?.Id);
        string VerseText(BibleReference r) => text?.Passage(r) is { Count: > 0 } v ? string.Join(" ", v.Select(x => x.Text)) : "";
        var items = new List<FrameworkElement>();
        switch (_notesTab)
        {
            case 0:
                // Highlights next to each other in a chapter with the same colour show as one passage.
                foreach (var g in L.Highlights.OrderByDescending(h => h.Created).GroupBy(h => (h.Book, h.Chapter, h.Color)))
                {
                    var verses = g.Select(h => h.Verse).OrderBy(v => v).ToList();
                    foreach (var run in Runs(verses))
                    {
                        var r = new BibleReference(g.Key.Book, g.Key.Chapter, run.First(), null, run.Count > 1 ? run.Last() : null);
                        var key = g.Key;
                        var vs = run;
                        items.Add(LibraryRow(r, VerseText(r), TimeKit.Brush(g.Key.Color), g.Max(h => h.Created), () =>
                        {
                            L.SetHighlight(vs.Select(v => (key.Book, key.Chapter, v)), null);
                            BibleApp.SaveLibrary();
                        }));
                    }
                }
                break;
            case 1:
                foreach (var n in L.Notes.OrderByDescending(n => n.Updated))
                {
                    var note = n;
                    items.Add(LibraryRow(n.Reference, n.Text, null, n.Updated, () => { L.Notes.Remove(note); BibleApp.SaveLibrary(); }, quote: n.Quote.Length > 0 ? n.Quote : VerseText(n.Reference)));
                }
                break;
            default:
                foreach (var b in L.Bookmarks.OrderByDescending(b => b.Created))
                {
                    var bm = b;
                    items.Add(LibraryRow(b.Reference, VerseText(b.Reference), null, b.Created, () => { L.Bookmarks.Remove(bm); BibleApp.SaveLibrary(); }));
                }
                break;
        }
        if (items.Count == 0)
        {
            var e = Text(_notesTab switch
            {
                0 => "Tap verses while reading and pick a colour to highlight them.",
                1 => "Tap verses while reading and choose Note to write about them. Notes can be exported as Markdown.",
                _ => "Tap verses while reading and choose Bookmark to keep your place.",
            }, 15, sub: true, wrap: true);
            e.Margin = new Thickness(4, 10, 4, 0);
            root.Children.Add(e);
        }
        foreach (var i in items) root.Children.Add(i);
        return Scroller(root);
    }

    /// <summary>Consecutive numbers grouped: 1,2,3,7,8 → [1,2,3], [7,8].</summary>
    static List<List<int>> Runs(List<int> sorted)
    {
        var list = new List<List<int>>();
        foreach (var v in sorted)
        {
            if (list.Count > 0 && list[^1][^1] == v - 1) list[^1].Add(v);
            else list.Add(new List<int> { v });
        }
        return list;
    }

    FrameworkElement LibraryRow(BibleReference r, string body, Brush? color, DateTime when, Action delete, string? quote = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (color is not null) g.Children.Add(new Border { Width = 6, CornerRadius = new CornerRadius(3), Background = color, Margin = new Thickness(0, 2, 12, 2) });
        var s = new StackPanel();
        s.Children.Add(Ui.Text($"{r} · {when.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}", 14, Accent, FontWeights.SemiBold));
        if (quote is not null && quote.Length > 0)
        {
            var q = Text(quote.Length > 220 ? quote[..220] + "…" : quote, 14, sub: true, wrap: true);
            q.FontStyle = FontStyles.Italic;
            q.Margin = new Thickness(0, 4, 0, 0);
            s.Children.Add(q);
        }
        var b = Text(body.Length > 400 ? body[..400] + "…" : body, 16, wrap: true);
        b.FontFamily = quote is null ? ScriptureFont : Theme.UiFont;
        b.Margin = new Thickness(0, 4, 0, 0);
        s.Children.Add(b);
        var open = new Border { Child = s, Background = Brushes.Transparent };
        Kit.Pressable(open, () => GoTo(r));
        AutomationProperties.SetName(open, r + ": " + body);
        Grid.SetColumn(open, 1);
        g.Children.Add(open);
        var del = IconButton(Glyph.Close, "Remove", delete, 40);
        del.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(del, 2);
        g.Children.Add(del);
        var card = Card(g, 16, new Thickness(14, 12, 8, 12));
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    // ───────── the share picture ─────────

    /// <summary>Background gradients and text colour for the share picture.</summary>
    internal static readonly (Color A, Color B, SolidColorBrush Fg)[] CardStyles =
    {
        (Color.FromRgb(0xE0, 0x6A, 0x4A), Color.FromRgb(0x5B, 0x2E, 0x8C), Frozen(new SolidColorBrush(Colors.White))),
        (Color.FromRgb(0x0F, 0x4C, 0x81), Color.FromRgb(0x2F, 0xA8, 0xB0), Frozen(new SolidColorBrush(Colors.White))),
        (Color.FromRgb(0x1D, 0x3B, 0x2A), Color.FromRgb(0x6A, 0x99, 0x4E), Frozen(new SolidColorBrush(Colors.White))),
        (Color.FromRgb(0xF6, 0xF0, 0xE4), Color.FromRgb(0xE2, 0xD3, 0xBA), Frozen(new SolidColorBrush(Color.FromRgb(0x2B, 0x22, 0x18)))),
        (Color.FromRgb(0x0B, 0x0C, 0x1C), Color.FromRgb(0x2C, 0x2F, 0x63), Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xEE, 0xE2)))),
    };

    /// <summary>Draws verses on a square card (1080 px) with WPF and returns the picture.</summary>
    static BitmapSource RenderCard(string text, string reference, string translation, int style, int px = 1080)
    {
        var (a, b, fg) = CardStyles[Math.Clamp(style, 0, CardStyles.Length - 1)];
        if (text.Length > 700) text = text[..700].TrimEnd() + "…";
        var grid = new Grid { Width = px, Height = px, Background = new LinearGradientBrush(a, b, 45) };
        // A soft glow in one corner.
        grid.Children.Add(new Border { Background = new RadialGradientBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF)) { Center = new Point(0.15, 0.1), GradientOrigin = new Point(0.15, 0.1), RadiusX = 0.8, RadiusY = 0.8 } });
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(px * 0.1) };
        var serif = new FontFamily("Georgia, Cambria, Times New Roman");
        var body = new TextBlock { Text = "“" + text + "”", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontFamily = serif, Foreground = fg };
        double size = 76;
        do
        {
            body.FontSize = size;
            body.LineHeight = size * 1.3;
            body.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            body.Measure(new Size(px * 0.8, double.PositiveInfinity));
            size -= 2;
        }
        while (body.DesiredSize.Height > px * 0.6 && size > 20);
        stack.Children.Add(body);
        stack.Children.Add(new TextBlock { Text = reference.ToUpper(CultureInfo.CurrentCulture), FontFamily = Theme.UiFont, FontSize = 36, FontWeight = FontWeights.SemiBold, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, px * 0.05, 0, 0) });
        stack.Children.Add(new TextBlock { Text = translation, FontFamily = Theme.UiFont, FontSize = 26, Foreground = fg, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) });
        grid.Children.Add(stack);
        grid.Children.Add(new TextBlock { Text = "Arctolite Bible", FontFamily = Theme.UiFont, FontSize = 22, Foreground = fg, Opacity = 0.55, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 40) });
        grid.Measure(new Size(px, px));
        grid.Arrange(new Rect(0, 0, px, px));
        grid.UpdateLayout();
        var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(grid);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>The share picture: pick a background, then copy it or save it as a PNG.</summary>
    async Task ShareImage(IReadOnlyList<Verse> verses, BibleReference reference)
    {
        if (verses.Count == 0) return;
        var t = BibleApp.Current;
        string text = string.Join(" ", verses.Select(v => v.Text)), abbr = t?.Name ?? "";
        int style = Math.Clamp(S.CardStyle, 0, CardStyles.Length - 1);
        BitmapSource bmp = RenderCard(text, reference.ToString(), abbr, style);
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Share " + reference));
            var img = new Image { Source = bmp, Width = 360, Height = 360, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            s.Children.Add(img);
            var swatches = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            for (int i = 0; i < CardStyles.Length; i++)
            {
                int idx = i;
                var sw = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Margin = new Thickness(6), Background = new LinearGradientBrush(CardStyles[i].A, CardStyles[i].B, 45), BorderBrush = Theme.Text, BorderThickness = new Thickness(i == style ? 3 : 0) };
                AutomationProperties.SetName(sw, "Background " + (i + 1));
                Kit.Pressable(sw, () =>
                {
                    style = idx;
                    S.CardStyle = idx;
                    BibleApp.Save();
                    bmp = RenderCard(text, reference.ToString(), abbr, style);
                    img.Source = bmp;
                    foreach (var (child, j) in swatches.Children.OfType<Border>().Select((c, j) => (c, j))) child.BorderThickness = new Thickness(j == style ? 3 : 0);
                });
                swatches.Children.Add(sw);
            }
            s.Children.Add(swatches);
            var copy = new GlassButton(G.Copy, "Copy picture");
            copy.Click += () =>
            {
                try { Clipboard.SetImage(bmp); Toast("Picture copied: paste it into a message or post"); }
                catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
            };
            var save = new GlassButton(G.Save, "Save PNG…");
            save.Click += () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { FileName = reference.ToString().Replace(":", ".") + ".png", Filter = "PNG picture|*.png", DefaultExt = ".png" };
                if (dlg.ShowDialog(this) != true) return;
                try
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(dlg.FileName);
                    enc.Save(f);
                    Toast("Saved");
                }
                catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
            };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(copy, save, ok));
            return TimeKit.Scroll(s, 700);
        }, 560);
        if (_tab == 1 && _selected.Count > 0) ClearSelection();
    }
}
