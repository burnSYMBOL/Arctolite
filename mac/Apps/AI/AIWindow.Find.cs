using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>Models the person found and downloaded, in models.json; they join the app's own list.</summary>
public sealed class FoundModels
{
    public List<AIModelInfo> All { get; set; } = [];
    static FoundModels? _now; static IReadOnlyList<AIModelInfo>? _own;
    static FoundModels Now => _now ??= AppHost.Load<FoundModels>(AIApp.Info, "models.json");
    internal static void Forget() { _now = null; if (_own is not null) AIHost.ExtraModels = _own; }
    /// <summary>Puts them in the list the engine and the window go by.</summary>
    internal static void Join() { _own ??= AIHost.ExtraModels; Now.All = (Now.All ?? []).Where(m => m is { Key.Length: > 0, File: not null } && Safe(m.File.Name) && (m.Projector is null || Safe(m.Projector.Name))).ToList(); AIHost.ExtraModels = [.. _own, .. Now.All]; }
    static bool Safe(string name) => name.Length > 0 && name == Path.GetFileName(name) && name[0] != '.';
    internal static bool Is(string key) => key.StartsWith("hf:", StringComparison.Ordinal);
    internal static void Add(AIModelInfo m) { Now.All.RemoveAll(x => x.Key == m.Key); Now.All.Add(m); AppHost.Save(AIApp.Info, Now, "models.json"); Join(); }
    internal static void Remove(string key) { if (Now.All.RemoveAll(x => x.Key == key) == 0) return; AppHost.Save(AIApp.Info, Now, "models.json"); Join(); }

    static byte[]? _engine;
    /// <summary>Whether the llama.cpp in the app knows this kind of model (their names are in its library, some as the end of a longer one). Off the UI thread.</summary>
    internal static bool EngineKnows(string kind)
    {
        if (kind.Length == 0 || AIHost.BundledRuntime is not { } dir) return true;
        try { _engine ??= Directory.GetFiles(dir, "libllama.*dylib").OrderByDescending(f => f.Length).Select(File.ReadAllBytes).FirstOrDefault() ?? []; } catch (IOException) { return true; }
        return _engine.Length == 0 || _engine.AsSpan().IndexOf(Encoding.ASCII.GetBytes(kind + "\0")) >= 0;
    }
}

/// <summary>"Find more models": searches Hugging Face when asked to, and shows size, fit and licence before anything is downloaded.</summary>
internal sealed partial class AIWindow
{
    string _findWords = ""; IReadOnlyList<(FoundRepo Repo, bool Known)>? _found; string? _findNote; bool _finding; string? _foundOpen; IReadOnlyList<FoundFile>? _foundFiles; string? _foundTrouble; FoundFile? _foundPick; int _findTurn;

    void RenderFind(StackPanel body, SettingsSession ss, Action redraw)
    {
        var card = SettingsSection(body, "Find more models", "Looks on Hugging Face, where most open models are published. Only the words you search for are sent, and only when you press Search. Models there are made by many people and not checked by Arctolite; some have no limits on what they write.");
        if (ss.S.Offline) { card.Children.Add(Line("Offline is on (Settings › Web search), so there's nothing to search.", Skin.SubText)); return; }
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 6) }; var go = new GlassButton(Glyph.Search, "Search") { MinHeight = 38, Margin = new Thickness(8, 0, 0, 0), IsEnabled = !_finding }; AutomationProperties.SetName(go, "Search for models"); DockPanel.SetDock(go, Dock.Right); row.Children.Add(go); var box = new GlassTextBox("Name, like “Qwen 4B”", _findWords, 14); AutomationProperties.SetName(box.Box, "Find models"); box.Box.TextChanged += (_, _) => _findWords = box.Text; row.Children.Add(box); card.Children.Add(row);
        void Start(string words) { if (!_finding) _ = Find(words); } go.Click += () => Start(_findWords); box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Start(_findWords); } };
        var hot = new GlassButton("sf:sparkles", "New and popular") { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !_finding, Margin = new Thickness(0, 0, 0, 8) }; hot.Click += () => { _findWords = ""; Start(""); }; card.Children.Add(hot);
        if (_finding) card.Children.Add(Line("Searching…", Skin.SubText)); if (_findNote is { } note) card.Children.Add(Line(note, WarnBrush));
        if (_found is { Count: 0 }) card.Children.Add(Line("Nothing found. Try fewer words, or the model's plain name.", Skin.SubText));
        foreach (var (r, known) in _found ?? []) { card.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke }); card.Children.Add(FoundCard(r, known, ss, redraw)); }

        async Task Find(string words)
        {
            if (_engine.Online is not { } http) { _findNote = "This needs the real engine."; redraw(); return; } int turn = ++_findTurn; _finding = true; _findNote = null; _found = null; _foundOpen = null; redraw();
            try { var l = await Task.Run(async () => (await ModelSearch.FindAsync(http, words, _sheetsCts.Token)).Select(r => (r, FoundModels.EngineKnows(r.Architecture))).ToList()); if (turn == _findTurn) _found = l; }
            catch (OperationCanceledException) { } catch (Exception ex) { if (ex is not IOException) Log.Warn("AI find models: " + ex.GetType().Name); if (turn == _findTurn) _findNote = ex.Message; }
            if (turn == _findTurn) { _finding = false; (_redrawModels ?? redraw)(); }
        }
    }

    Control FoundCard(FoundRepo r, bool known, SettingsSession ss, Action redraw)
    {
        long ram = TotalRam; var c = new StackPanel { Margin = new Thickness(0, 10) }; var title = new WrapPanel(); var n = Ui.Text(r.Name, 15.5, Skin.Text, FontWeights.SemiBold, wrap: true); n.Margin = new Thickness(0, 0, 10, 4); title.Children.Add(n);
        if (r.Parameters > 0) { double b = r.Parameters / 1e9; var fit = ModelFit.Check(ModelCatalog.RamFor((long)(r.Parameters * 0.6), b), ram); title.Children.Add(fit switch { RamFit.Ok => Badge("Fits this Mac", GoodBrush), RamFit.Short => Badge("Too big for this Mac", BadBrush), _ => Badge("Tight on this Mac", CautionBrush, null, CautionTextBrush) }); }
        if (r.Thinks) title.Children.Add(Badge("Can think", null, "")); if (r.Tools) title.Children.Add(Badge("Knows tools", null)); c.Children.Add(title);
        c.Children.Add(Line(string.Join(" · ", new[] { "By " + r.Author, r.Parameters > 0 ? $"{r.Parameters / 1e9:0.#}B" : null, r.Downloads > 0 ? $"{r.Downloads:#,0} downloads" : null, r.Updated is { } u ? "changed " + u.LocalDateTime.ToString("d MMM yyyy") : null }.OfType<string>()), Skin.SubText)); c.Children.Add(LinkLine("Licence: ", r.Licence, r.LicenceUrl, "", 12.5));
        if (!known) { c.Children.Add(Line("Needs a newer engine than this app has.", WarnBrush)); return c; } if (r.Gated) { c.Children.Add(LinkLine("Its maker asks for an account and an agreement: ", "open its page", r.Page, ", then use “Your own model” below.", 13)); return c; }
        var acts = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; GlassButton B(string? g, string text, string name, bool accent = false) { var b = new GlassButton(g, text, accent: accent) { MinHeight = 36, Margin = new Thickness(0, 0, 8, 4) }; AutomationProperties.SetName(b, name); acts.Children.Add(b); return b; }
        if (_foundOpen != r.Id) { B("sf:arrow.down.circle", "Sizes and download…", "Sizes of " + r.Name).Click += () => _ = Open(); B(Glyph.Globe, "Its page", "Page of " + r.Name).Click += () => OpenLink(r.Page); c.Children.Add(acts); return c; }
        if (_foundTrouble is { } t) { c.Children.Add(Line(t, WarnBrush)); B(Glyph.Refresh, "Try again", "Try again").Click += () => _ = Open(); c.Children.Add(acts); return c; } if (_foundFiles is not { } files) { c.Children.Add(Line("Looking at its files…", Skin.SubText)); return c; }
        if (_foundPick is not { } f) { c.Children.Add(Line("There's no file here that runs on a Mac in one piece.", WarnBrush)); return c; } var eyes = files.Where(x => x.Vision).OrderBy(x => x.Path.Contains("F16", StringComparison.OrdinalIgnoreCase) && !x.Path.Contains("BF16", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenByDescending(x => x.Size).FirstOrDefault(); var m = ModelSearch.ToModel(r, f, eyes);
        var fitness = ModelCatalog.Fitness(m, ram, DedicatedVram); c.Children.Add(Line($"{f.Packing}: {Bytes(f.Size)}, {ModelSearch.Quality(f.Packing)}." + (eyes is null ? "" : $" Its part that sees pictures: {Bytes(eyes.Size)}."), Skin.Text)); c.Children.Add(Line(ModelFit.Text(m.RamBytes, ram), ModelFit.Check(m.RamBytes, ram) == RamFit.Ok ? Skin.SubText : WarnBrush));
        if (SafeInstalled(m.Key)) { c.Children.Add(Line("It's downloaded: see the list above.", Skin.SubText)); }
        else if (_modelDownloads.ContainsKey(m.Key)) c.Children.Add(Line("It's being downloaded: see the list above.", Skin.SubText));
        else
        {
            bool see = eyes is not null && Prefs.IncludeVision; if (eyes is not null) { var v = new DockPanel { MinHeight = 38 }; var sw = SettingsToggle(see, x => { Prefs.IncludeVision = x; AIApp.SavePrefs(); redraw(); }); AutomationProperties.SetName(sw, "Include vision for " + r.Name); sw.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(sw, Dock.Right); v.Children.Add(sw); var w = Ui.Text("With the part that sees pictures", 14, Skin.Text); w.VerticalAlignment = VerticalAlignment.Center; v.Children.Add(w); c.Children.Add(v); }
            B(Glyph.Download, $"Download ({Bytes(f.Size + (see ? eyes!.Size : 0))})", "Download " + m.Name, true).Click += () => { FoundModels.Add(m); _ = DownloadModel(m, see, redraw); };
        }
        var sizes = files.Where(x => !x.Vision).ToList(); if (sizes.Count > 1) { var b = B(null, "Other sizes…", "Other sizes of " + r.Name); b.Click += async () => { int k = await Sheets.Pick("Other sizes", sizes.Select(x => (x == f ? Glyph.Check : "", $"{(x.Packing.Length > 0 ? x.Packing : Path.GetFileName(x.Path))} · {Bytes(x.Size)} · {ModelSearch.Quality(x.Packing)}")).ToList(), "Smaller is quicker, bigger is better."); if (k >= 0) { _foundPick = sizes[k]; redraw(); } }; }
        B(null, "Close", "Close " + r.Name).Click += () => { _foundOpen = null; redraw(); }; c.Children.Add(acts); return c;

        async Task Open()
        {
            _foundOpen = r.Id; _foundFiles = null; _foundTrouble = null; _foundPick = null; redraw();
            try { var l = await Task.Run(() => ModelSearch.FilesAsync(_engine.Online!, r, _sheetsCts.Token)); if (_foundOpen != r.Id) return; _foundFiles = l; _foundPick = ModelSearch.Best(l, ram); }
            catch (OperationCanceledException) { return; } catch (Exception ex) { if (_foundOpen != r.Id) return; _foundTrouble = ex.Message; }
            (_redrawModels ?? redraw)();
        }
    }
}
