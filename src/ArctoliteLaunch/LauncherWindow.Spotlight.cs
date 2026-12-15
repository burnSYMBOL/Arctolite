using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Arctolite.Core.Search;
using Arctolite.Core.Search.Universal;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite;

/// <summary>
/// Spotlight-style search around the app results: instant answers (calculator, unit and currency conversion, date
/// maths, the time elsewhere), Windows Settings pages, what's inside the Arctolite apps (notes, mail, messages,
/// events, reminders, AI chats, Bible verses) and files — fetched in the background a moment after typing stops,
/// each source's group appearing as it's ready, best first — and a "Search the web" row. Enter runs the top result.
/// </summary>
public sealed partial class LauncherWindow
{
    readonly Debouncer _fileSearchDebounce = new(TimeSpan.FromMilliseconds(220));
    CancellationTokenSource? _fileSearchCts;
    AppContentSearch? _contentSearch;
    AppContentSearch ContentSearch => _contentSearch ??= new AppContentSearch(Brand.HasCompanions);
    /// <summary>Arctolite AI's short answer under its row (only while the model is already loaded).</summary>
    readonly UI.Apps.AI.Suite.SpotlightAnswer _aiAnswer = new();

    void ShowSpotlight(string q, List<(string id, string name, ImageSource icon)> apps, GridMetrics m)
    {
        var ss = S.Search;
        _aiAnswer.Cancel();
        var answers = new List<SpotlightRow>();
        // Maths, units and (with rates on hand) currency, then dates and the time elsewhere: worked out here, instantly.
        var rates = ss.Currency ? CurrencyRates.Current?.Rates : null;
        foreach (var a in InstantAnswers.Answer(q, DateTimeOffset.Now, rates, calculator: ss.QuickAnswers, dates: ss.DateAnswers))
        {
            if (a.Kind == InstantKind.Currency) continue; // below, with the rates' date and the fetch
            var copy = a.Copy;
            answers.Add(new SpotlightRow(a.Heading, AnswerGlyph(a.Kind), a.Value, a.Detail, () => CopyAnswer(copy), "Copy"));
        }
        if (ss.Currency && CurrencyConverter.TryParse(q, out var amount, out var from, out var to))
        {
            if (CurrencyRates.Current is { } cur && CurrencyConverter.TryConvert(cur.Rates, amount, from, to, out var res))
            {
                var text = res.ToString(res >= 100 ? "#,0.00" : "#,0.####", CultureInfo.CurrentCulture) + " " + to;
                answers.Add(new SpotlightRow("Currency", "", text, $"{amount.ToString("#,0.##", CultureInfo.CurrentCulture)} {from} · {CurrencyRates.DateText(cur.Date)}", () => CopyAnswer(text), "Copy"));
            }
            if (!CurrencyRates.Fresh)
            {
                // Fetch today's rates in the background; the answer appears (or updates) when they arrive.
                var asked = q;
                _ = CurrencyRates.RefreshAsync().ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion && t.Result)
                        Dispatcher.BeginInvoke(() => { if (_search.Query.Trim() == asked) UpdateSearch(); });
                }, TaskScheduler.Default);
                if (CurrencyRates.Current is null) answers.Add(new SpotlightRow("Currency", "", $"{from} to {to}", "Getting today's exchange rates…", () => { }));
            }
        }

        var rows = new List<SpotlightRow>();
        if (Brand.HasCompanions && Arctolite.Core.Settings.AIGate.Enabled && LooksLikeQuestion(q))
        {
            var question = q.Trim();
            rows.Add(new SpotlightRow(SearchView.AISection, Glyph.Smart, $"Ask Arctolite AI: {question}", "Answered privately on this PC",
                () => OpenBuiltIn("ai", "ask:" + question)));
        }
        if (ss.SettingsPages)
            foreach (var p in SettingsPages.Find(q, 4))
                rows.Add(new SpotlightRow("Settings", Glyph.Settings, p.Name, "Windows Settings › " + p.Group, () => OpenUri(p.Uri)));
        if (ss.WebSearch)
        {
            var engine = S.Browser.Search;
            rows.Add(new SpotlightRow(SearchView.WebSection, Glyph.Globe, $"Search the web for “{q}”", WebSearch.Name(engine) + (Brand.HasCompanions ? " in Arctolite Browser" : ""),
                () => OpenWeb(WebSearch.Url(engine, q))));
        }

        _fileSearchCts?.Cancel();
        var query = new SearchQuery(q) { Max = 4 };
        bool content = !query.TooShort && ContentSearch.Search.Providers.Any(IncludeSource);
        _searchView.ShowSpotlight(answers, apps, rows, m, S.Layout, q, content);
        if (Brand.HasCompanions && Arctolite.Core.Settings.AIGate.Enabled && LooksLikeQuestion(q))
        {
            var asked = q;
            var question = q.Trim();
            _aiAnswer.Start(question, () => _search.Query == asked && _searchView.IsVisible,
                card => _searchView.SetInlineAnswer(asked, card), () => OpenBuiltIn("ai", "ask:" + question));
        }
        if (!content) return;
        // Things the provider reads that live on the UI thread: which phone and which Bible translation.
        var cs = ContentSearch;
        try
        {
            cs.MessagesDevice = UI.Apps.Messages.MessagesApp.Settings.DeviceId;
            cs.BiblePath = UI.Apps.Bible.BibleApp.Current is { } t ? Path.Combine(UI.Apps.Bible.BibleApp.TextsDir, Core.Apps.Bible.BibleCatalog.FileName(t)) : null;
        }
        catch (Exception ex) { Log.Info("Search sources: " + ex.Message); }
        var include = cs.Search.Providers.Where(IncludeSource).Select(p => p.Key).ToHashSet();
        var cts = _fileSearchCts = new CancellationTokenSource();
        _fileSearchDebounce.Run(async () =>
        {
            if (cts.IsCancellationRequested) return;
            try
            {
                await cs.Search.RunAsync(query, p => include.Contains(p.Key),
                    g => Dispatcher.BeginInvoke(() =>
                    {
                        if (cts.IsCancellationRequested || _search.Query.Trim() != q) return;
                        _searchView.SetGroup(q, g.Key, g.Title, g.Best, g.Results.Select(ResultRow).ToList());
                    }),
                    cts.Token,
                    (p, ex) => Log.Info($"Search: {p.Key} failed ({ex.GetType().Name})")); // never the content searched
                if (!cts.IsCancellationRequested) _ = Dispatcher.BeginInvoke(() => { if (_search.Query.Trim() == q) _searchView.SearchFinished(q); });
            }
            catch (Exception ex) { Log.Error("Search failed", ex); } // an async void: never let it take the launcher down
        });
    }

    /// <summary>
    /// A source is searched when it's switched on in Settings › Search and its app is neither hidden nor locked
    /// (a locked app's content stays out of search, not just its window).
    /// </summary>
    bool IncludeSource(ISearchProvider p)
    {
        var ss = S.Search;
        if (p.Key == "files") return ss.Files;
        if (!Brand.HasCompanions || !ss.SourceOn(p.Key)) return false;
        if (!Arctolite.Core.Settings.AIGate.AppAllowed(p.AppKey)) return false; // AI chats stay out of search while AI is off
        var id = ArctoliteApps.Get(p.AppKey).ShortcutId;
        return _vm.Data.User.Find(id)?.Hidden != true && !Lock.IsLocked(id);
    }

    static string AnswerGlyph(InstantKind k) => k switch
    {
        InstantKind.Conversion => "\uE8AB", InstantKind.Date => "\uE787", InstantKind.Time => "\uE917", _ => "\uE8EF",
    };

    /// <summary>The icon for a kind of result (Segoe Fluent Icons).</summary>
    static string ResultGlyph(string iconKey) => iconKey switch
    {
        "note" => "\uE70B", "mail" => "\uE715", "message" => "\uE8BD", "event" => "\uE787", "chat" => Glyph.Smart,
        "reminder" => "\uE9D5", "verse" => "\uE736", "folder" => Glyph.Folder, _ => Glyph.Document,
    };

    SpotlightRow ResultRow(SearchResult r)
    {
        if (r.AppKey == "files" && r.Argument is { } path)
            return FileRow(new FileHit(path, r.Title, r.IconKey == "folder", r.When));
        return new SpotlightRow("", ResultGlyph(r.IconKey), r.Title, r.Subtitle, () => OpenSearchResult(r));
    }

    /// <summary>Opens the app at the result (its opener reads the argument).</summary>
    void OpenSearchResult(SearchResult r)
    {
        if (r.AppKey == "ai" && AppLinks.TryParseAIConversation(r.Argument, out var id))
        {
            try { StepBehindForApp("opened Arctolite AI"); UI.Apps.AI.AIApp.OpenConversation(id); }
            catch (Exception ex) { Log.Error("Arctolite AI failed to open", ex); _toast.Show("Arctolite AI couldn't open: " + ex.Message); }
            return;
        }
        OpenBuiltIn(r.AppKey, r.Argument);
    }

    SpotlightRow FileRow(FileHit h)
    {
        var folder = Path.GetDirectoryName(h.Path) ?? h.Path;
        string glyph = h.IsFolder ? Glyph.Folder : Path.GetExtension(h.Path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".heic" or ".bmp" or ".tif" or ".tiff" or ".svg" => Glyph.Picture,
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" or ".wmv" or ".mp3" or ".flac" or ".wav" or ".m4a" or ".ogg" or ".aac" => Glyph.Play,
            ".cs" or ".js" or ".ts" or ".py" or ".json" or ".xml" or ".html" or ".css" or ".cpp" or ".h" or ".java" or ".ps1" => Glyph.Code,
            ".exe" or ".msi" => Glyph.Apps,
            _ => Glyph.Document,
        };
        var when = h.Modified is { } d ? " · " + d.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) : "";
        return new SpotlightRow("Files and folders", glyph, h.Name, folder + when, () => OpenSearchedFile(h), null, anchor =>
        {
            _menu.Show(h.Name, new List<MenuItemSpec>
            {
                new(Glyph.Open, "Open", () => OpenSearchedFile(h)),
                new(Glyph.FolderOpen, "Open file location", () => OpenFolder(folder)),
                new(Glyph.Copy, "Copy path", () => { try { Clipboard.SetText(h.Path); _toast.Show("Path copied"); } catch { } }),
            }, BoundsInRoot(anchor));
        });
    }

    void OpenSearchedFile(FileHit h)
    {
        if (h.IsFolder) { OpenFolder(h.Path); return; }
        if (FileOps.Open(h.Path, out var err)) HideLauncher();
        else _toast.Show("That file couldn't be opened: " + err);
    }

    /// <summary>A question for Arctolite AI: at least three words, or ending with a question mark.</summary>
    static bool LooksLikeQuestion(string q)
    {
        var t = q.Trim();
        return t.EndsWith('?') && t.Length > 2 || t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3;
    }

    void OpenWeb(string url)
    {
        if (Brand.HasCompanions) OpenArctoliteBrowser(url);
        else OpenUri(url); // Arctolite Home: the default browser
    }

    void CopyAnswer(string text)
    {
        try { Clipboard.SetText(text); _toast.Show("Copied " + text); }
        catch { _toast.Show("The clipboard is busy. Try again."); }
    }

    void RunSpotlightRow(SpotlightRow r)
    {
        _vm.RecordSearch(_search.Query);
        try { r.Run(); }
        catch (Exception ex) { Log.Error("Search result failed", ex); _toast.Show("That didn't work: " + ex.Message); }
    }
}
