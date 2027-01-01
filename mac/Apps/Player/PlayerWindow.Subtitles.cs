using System.Globalization;
using Arctolite.Core.Apps.Player;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's subtitles: delay (live, 50 ms steps), the look (size, colour, a box behind the text, how
/// high they sit), the text encoding of older subtitle files, and downloading from OpenSubtitles.com.
/// The look is an engine option in VLC, so changing it restarts the engine and carries on at the same spot.
/// </summary>
public sealed partial class PlayerWindow
{
    static readonly (string name, string hex)[] SubColors =
    {
        ("White", "#FFFFFFFF"), ("Yellow", "#FFFFE14D"), ("Light gray", "#FFD0D0D0"), ("Cyan", "#FF7FE8FF"), ("Light green", "#FFA8F0A0"), ("Pink", "#FFFFB3D9"),
    };
    static readonly (string name, string code)[] SubEncodings =
    {
        ("Automatic", ""), ("Western (1252)", "CP1252"), ("Central European (1250)", "CP1250"), ("Cyrillic (1251)", "CP1251"), ("Greek (1253)", "CP1253"),
        ("Turkish (1254)", "CP1254"), ("Hebrew (1255)", "CP1255"), ("Arabic (1256)", "CP1256"), ("Baltic (1257)", "CP1257"), ("Vietnamese (1258)", "CP1258"),
        ("Thai", "CP874"), ("Chinese simplified", "GB18030"), ("Chinese traditional", "Big5"), ("Japanese", "Shift_JIS"), ("Korean", "EUC-KR"),
    };

    string? _osKey;
    /// <summary>The OpenSubtitles API key, from the Keychain (read once, when it's needed).</summary>
    string OsKey { get => _osKey ??= Secrets.Get("opensubtitles.key"); set { if (value == OsKey) return; _osKey = value; if (!Secrets.Put("opensubtitles.key", value)) Toast("The Keychain didn't take the key: it's kept until you quit"); } }
    string? _osToken, _osBase;   // OpenSubtitles sign-in for this window
    string? _osTokenFor;

    void SetSubtitleDelay(long ms)
    {
        _spuDelayMs = Math.Clamp(ms, -60_000, 60_000);
        long us = _spuDelayMs * 1000;
        Vlc(() => _mp?.SetSpuDelay(us));
        // Kept for this video: coming back to it later (or reopening it) uses the same timing.
        if (_list.Count > 0)
        {
            var key = SubtitleSearch.DelayKey(_list[_index]);
            if (_spuDelayMs == 0) { if (_s.SubtitleDelays.Remove(key)) _saveQuietly(); }
            else { _s.SubtitleDelays[key] = _spuDelayMs; _saveQuietly(); }
        }
    }

    long SavedSubtitleDelay(string path) => _s.SubtitleDelays.TryGetValue(SubtitleSearch.DelayKey(path), out var d) ? Math.Clamp(d, -60_000, 60_000) : 0;

    /// <summary>
    /// Opens a web search for this video's subtitles in your browser (no subtitle site has a keyless API apps may
    /// use). Then load the file or drop it on the player.
    /// </summary>
    void SearchWebForSubtitles()
    {
        CloseMenu();
        if (_list.Count == 0) { Flash("Open a video first"); return; }
        var url = SubtitleSearch.SearchUrl(SubtitleSearch.WebQuery(_list[_index], _s.SubtitleLanguages));
        Mac.OpenUrl(url);
        Toast("Download a .srt, then drop it here or load it", "Load…", LoadSubtitleDialog);
    }

    /// <summary>G / H keys: subtitles 50 ms earlier / later.</summary>
    void NudgeSubtitleDelay(long by)
    {
        SetSubtitleDelay(_spuDelayMs + by);
        Flash("Subtitle delay " + FmtDelay(_spuDelayMs));
    }

    async Task ShowSubtitleSheet()
    {
        CloseMenu();
        string encodingBefore = _s.SubtitleEncoding;
        await Sheets.Show<bool?>(done =>
        {
            var page = new StackPanel { Margin = new Thickness(8, 0, 18, 6) };
            page.Children.Add(SheetHost.Header("Subtitles"));
            void Label(string text, string? detail = null)
            {
                var t = Ui.Text(text, 14, Skin.Text, FontWeights.SemiBold);
                t.Margin = new Thickness(0, 16, 0, 4);
                page.Children.Add(t);
                if (detail is not null) page.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true));
            }

            Label("Delay", "If words show before or after they're spoken. Later (+) waits longer. Saved for this video; keys G and H too.");
            page.Children.Add(DelayRow(() => _spuDelayMs, SetSubtitleDelay, "Subtitle delay"));

            Label("Look", "Applied when you close this sheet (the video carries on from the same spot).");
            var sizeHead = Ui.Text($"Size: {_s.SubtitleSize}%", 14, Skin.SubText);
            sizeHead.Margin = new Thickness(0, 8, 0, 0);
            page.Children.Add(sizeHead);
            var size = new GlassSlider(50, 300, _s.SubtitleSize, 5);
            AutomationProperties.SetName(size, "Subtitle size");
            size.ValueChanged += v => { _s.SubtitleSize = (int)Math.Round(v); sizeHead.Text = $"Size: {_s.SubtitleSize}%"; };
            page.Children.Add(size);

            var fontRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; GlassButton font = new(null, FontLabel) { Margin = new Thickness(0, 0, 10, 4) }; AutomationProperties.SetName(font, "Subtitle font"); font.Click += async () => { if (await PickSubtitleFont() is not { } f) return; PlayerMore.Value.SubtitleFont = f; PlayerMore.Save(); font.Text = FontLabel; AutomationProperties.SetName(font, "Subtitle font"); }; fontRow.Children.Add(font);
            var bold = new GlassButton(null, "Bold", accent: PlayerMore.Value.SubtitleBold) { Margin = new Thickness(0, 0, 0, 4) }; bold.Click += () => { PlayerMore.Value.SubtitleBold ^= true; PlayerMore.Save(); bold.SetAccent(PlayerMore.Value.SubtitleBold); }; fontRow.Children.Add(bold); page.Children.Add(fontRow); page.Children.Add(Ui.Text("Subtitles that bring their own look (many .ass files) keep it.", 12, Skin.SubText, wrap: true));

            var colorHead = Ui.Text("Colour", 14, Skin.SubText);
            colorHead.Margin = new Thickness(0, 8, 0, 4);
            page.Children.Add(colorHead);
            int colorIndex = Array.FindIndex(SubColors, c => string.Equals(c.hex, _s.SubtitleColor, StringComparison.OrdinalIgnoreCase));
            var colors = new ChoiceChips(SubColors.Select(c => c.name).ToArray(), Math.Max(0, colorIndex));
            colors.SelectionChanged += i => _s.SubtitleColor = SubColors[i].hex;
            page.Children.Add(colors);

            var boxHead = Ui.Text("Box behind the text", 14, Skin.SubText);
            boxHead.Margin = new Thickness(0, 8, 0, 4);
            page.Children.Add(boxHead);
            int[] boxes = { 0, 40, 65, 100 };
            int boxIndex = Array.IndexOf(boxes, _s.SubtitleBackground);
            var box = new ChoiceChips(new[] { "None", "Light", "Medium", "Solid" }, boxIndex < 0 ? (_s.SubtitleBackground > 0 ? 2 : 0) : boxIndex);
            box.SelectionChanged += i => _s.SubtitleBackground = boxes[i];
            page.Children.Add(box);

            var outlineHead = Ui.Text("Outline around the letters", 14, Skin.SubText);
            outlineHead.Margin = new Thickness(0, 8, 0, 4);
            page.Children.Add(outlineHead);
            int[] outlines = { 0, 2, 4, 6 };
            var outline = new ChoiceChips(new[] { "None", "Thin", "Normal", "Thick" }, Math.Max(0, Array.IndexOf(outlines, _s.SubtitleOutline)));
            outline.SelectionChanged += i => _s.SubtitleOutline = outlines[i];
            page.Children.Add(outline);

            var posHead = Ui.Text(_s.SubtitleMargin == 0 ? "Position: normal" : $"Position: {_s.SubtitleMargin} px higher", 14, Skin.SubText);
            posHead.Margin = new Thickness(0, 8, 0, 0);
            page.Children.Add(posHead);
            var pos = new GlassSlider(0, 400, _s.SubtitleMargin, 5);
            AutomationProperties.SetName(pos, "Subtitle position");
            pos.ValueChanged += v => { _s.SubtitleMargin = (int)Math.Round(v); posHead.Text = _s.SubtitleMargin == 0 ? "Position: normal" : $"Position: {_s.SubtitleMargin} px higher"; };
            page.Children.Add(pos);

            Label("Text encoding", "For older subtitle files that show wrong letters. Automatic tries Unicode first, then this Mac's language.");
            int encIndex = Array.FindIndex(SubEncodings, e => string.Equals(e.code, _s.SubtitleEncoding, StringComparison.OrdinalIgnoreCase));
            var enc = new ChoiceChips(SubEncodings.Select(e => e.name).ToArray(), Math.Max(0, encIndex));
            enc.SelectionChanged += i => _s.SubtitleEncoding = SubEncodings[i].code;
            page.Children.Add(enc);

            Label("Find subtitles", "Search the web for this video's subtitles, download a .srt file, then load it here or drop it on the player.");
            var findRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var web = new GlassButton(Glyph.Search, "Search the web…", accent: true) { Margin = new Thickness(0, 0, 8, 8) };
            web.Click += () => { done(true); SearchWebForSubtitles(); };
            var load = new GlassButton("\uE8E5", "Load a subtitle file…") { Margin = new Thickness(0, 0, 8, 8) };
            load.Click += () => { done(true); LoadSubtitleDialog(); };
            findRow.Children.Add(web); findRow.Children.Add(load);
            page.Children.Add(findRow);

            Label("Download from OpenSubtitles.com", "Needs your own free API key from opensubtitles.com.");
            var dl = new GlassButton(Glyph.Download, "Find subtitles for this video…", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            dl.Click += () => { done(true); _ = DownloadSubtitles(); };
            page.Children.Add(dl);
            var account = new GlassButton(Glyph.Settings, "API key, languages and account…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            account.Click += () => _ = ShowOpenSubtitlesSetup();
            page.Children.Add(account);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return dock;
        }, 600);
        _save();
        ShowControls();
        if (!EngineArgs().SequenceEqual(_engineArgs)) await RebuildEngine(); // a new look: a new engine (same spot)
        else if (!string.Equals(encodingBefore, _s.SubtitleEncoding, StringComparison.Ordinal) && _mp is not null && _list.Count > 0 && _mp.Length > 0)
            ReopenHere(Math.Max(1, _mp.Time), !_mp.IsPlaying, _mp.Rate); // the encoding is read when a file opens
    }

    // ───────── OpenSubtitles ─────────

    /// <summary>The API key (with how to get one), the languages to look for and an optional account.</summary>
    async Task<bool> ShowOpenSubtitlesSetup()
    {
        var r = await Sheets.Show<bool?>(done =>
        {
            var page = new StackPanel { Margin = new Thickness(8, 0, 18, 6) };
            page.Children.Add(SheetHost.Header("OpenSubtitles.com", "Arctolite Player can find subtitles that match your video on OpenSubtitles.com. OpenSubtitles asks each person for a free API key:"));
            foreach (var step in new[]
            {
                "1.  Make a free account at opensubtitles.com and sign in.",
                "2.  Open your profile › API consumers (opensubtitles.com/consumers) and choose “New consumer”. Any name will do.",
                "3.  Copy its API key and paste it below.",
            })
            {
                var t = Ui.Text(step, 13.5, Skin.Text, wrap: true);
                t.Margin = new Thickness(0, 0, 0, 6);
                page.Children.Add(t);
            }
            var site = new GlassButton(Glyph.Globe, "Open opensubtitles.com/consumers") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 10) };
            site.Click += () => Mac.OpenUrl("https://www.opensubtitles.com/en/consumers");
            page.Children.Add(site);

            page.Children.Add(Ui.Text("API key", 14, Skin.SubText));
            var key = new GlassTextBox("Paste the API key", OsKey);
            page.Children.Add(key);
            var langLabel = Ui.Text("Languages (codes, separated by commas: en, es, fr, pt-br…)", 14, Skin.SubText);
            langLabel.Margin = new Thickness(0, 12, 0, 0);
            page.Children.Add(langLabel);
            var langs = new GlassTextBox("en", _s.SubtitleLanguages);
            page.Children.Add(langs);

            var accLabel = Ui.Text("Account (optional)", 14, Skin.Text, FontWeights.SemiBold);
            accLabel.Margin = new Thickness(0, 16, 0, 2);
            page.Children.Add(accLabel);
            page.Children.Add(Ui.Text("Without an account OpenSubtitles allows a few downloads a day; signed in, more. The key and the password are kept in this Mac's Keychain, not in a file.", 12, Skin.SubText, wrap: true));
            var user = new GlassTextBox("User name", _s.OpenSubtitlesUser);
            user.Margin = new Thickness(0, 6, 0, 0);
            page.Children.Add(user);
            var pass = new GlassTextBox("Password", "") { Margin = new Thickness(0, 8, 0, 0) };
            pass.Box.PasswordChar = '•';
            if (_s.OpenSubtitlesUser.Length > 0) pass.Box.PlaceholderText = "Password (saved: type to change it)";
            page.Children.Add(pass);

            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () =>
            {
                OsKey = key.Text.Trim();
                var codes = langs.Text.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().ToLowerInvariant())
                    .Where(l => l.Length is >= 2 and <= 7 && l.All(ch => char.IsAsciiLetter(ch) || ch == '-')).Distinct().Take(8).ToList();
                _s.SubtitleLanguages = codes.Count == 0 ? "en" : string.Join(",", codes);
                _s.OpenSubtitlesUser = user.Text.Trim();
                if (pass.Text.Length > 0 || _s.OpenSubtitlesUser.Length == 0) Secrets.Put("opensubtitles.password", _s.OpenSubtitlesUser.Length == 0 ? "" : pass.Text);
                _osToken = null; // sign in again with the new details
                _save();
                done(true);
            };
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(cancel, save);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return dock;
        }, 580);
        return r == true;
    }

    /// <summary>Signs in when an account is set (once per window). Failing to sign in still searches without it.</summary>
    async Task EnsureOpenSubtitlesLogin()
    {
        if (_s.OpenSubtitlesUser.Length == 0) { _osToken = null; _osBase = null; return; }
        if (_osToken is not null && _osTokenFor == _s.OpenSubtitlesUser) return;
        var password = Secrets.Get("opensubtitles.password");
        if (password.Length == 0) return;
        try
        {
            var (token, baseUrl) = await OpenSubtitles.LoginAsync(OsKey, _s.OpenSubtitlesUser, password);
            _osToken = token; _osBase = baseUrl; _osTokenFor = _s.OpenSubtitlesUser;
        }
        catch (Exception ex) { Log.Warn("OpenSubtitles sign-in: " + ex.Message); Flash("Couldn't sign in to OpenSubtitles: searching without the account"); }
    }

    /// <summary>Searches OpenSubtitles for the playing video, shows the results, then downloads and loads the one you pick.</summary>
    async Task DownloadSubtitles()
    {
        CloseMenu();
        if (_list.Count == 0 || _mp is null) { Flash("Open a video first"); return; }
        if (IsLink) { Toast("OpenSubtitles recognises files on this Mac, not links. Load a subtitle file instead"); return; }
        if (string.IsNullOrWhiteSpace(OsKey) && (!await ShowOpenSubtitlesSetup() || string.IsNullOrWhiteSpace(OsKey))) return;
        var video = _list[_index];
        var languages = _s.SubtitleLanguages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var cts = new CancellationTokenSource(); // not disposed: the search may still be finishing when the sheet closes
        var picked = await Sheets.Show<SubtitleResult?>(done =>
        {
            var page = new StackPanel { Margin = new Thickness(8, 0, 18, 6) };
            page.Children.Add(SheetHost.Header("Download subtitles", $"{Path.GetFileName(video)} · {string.Join(", ", languages)}"));
            var status = Ui.Text("Searching OpenSubtitles.com…", 15, Skin.SubText, wrap: true);
            page.Children.Add(status);
            var list = new StackPanel();
            page.Children.Add(list);
            var settings = new GlassButton(Glyph.Settings, "Languages and account…");
            settings.Click += () => { cts.Cancel(); done(null); _ = ShowOpenSubtitlesSetup(); };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => { cts.Cancel(); done(null); };

            _ = Search();
            async Task Search()
            {
                try
                {
                    await EnsureOpenSubtitlesLogin();
                    var hash = await Task.Run(() => OpenSubtitles.MovieHash(video));
                    var results = await OpenSubtitles.SearchAsync(OsKey, _osToken, hash, OpenSubtitles.QueryFromFileName(video), languages, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (results.Count == 0) { status.Text = "Nothing found. Try other languages, or rename the file to the film or episode's name."; return; }
                    status.Text = results.Any(r => r.HashMatch) ? "Marked ✓ = made for this exact file." : "Pick one (none were made for this exact file, so timing may need the delay).";
                    foreach (var r in results) list.Children.Add(ResultRow(r, () => done(r)));
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (cts.IsCancellationRequested) return;
                    Log.Warn("OpenSubtitles search: " + ex.Message);
                    status.Text = ex is OpenSubtitles.ApiException ? ex.Message : "Couldn't reach OpenSubtitles.com. Check the internet connection.";
                }
            }

            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(settings, cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return dock;
        }, 640);
        cts.Cancel();
        if (picked is null) return;
        Flash("Downloading subtitles…");
        try
        {
            var (link, name, remaining) = await OpenSubtitles.DownloadLinkAsync(OsKey, _osToken, _osBase, picked.FileId);
            var bytes = await OpenSubtitles.FetchAsync(link);
            var path = await Task.Run(() => SaveSubtitle(video, picked, string.IsNullOrWhiteSpace(name) ? picked.FileName : name, bytes));
            if (_list.Count == 0 || !string.Equals(_list[_index], video, StringComparison.OrdinalIgnoreCase)) { Flash("Saved " + Path.GetFileName(path)); return; }
            AddSubtitle(path);
            if (remaining >= 0) Flash($"Subtitles loaded · {remaining} downloads left today");
        }
        catch (Exception ex)
        {
            Log.Warn("OpenSubtitles download: " + ex.Message);
            Flash(ex is OpenSubtitles.ApiException ? ex.Message : "Couldn't download those subtitles");
        }
    }

    FrameworkElement ResultRow(SubtitleResult r, Action pick)
    {
        var b = new GlassButton(null, "") { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 60, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(14, 8, 14, 8) };
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var top = Ui.Text((r.HashMatch ? "✓  " : "") + (string.IsNullOrWhiteSpace(r.Release) ? r.FileName : r.Release), 14, Skin.Text, FontWeights.SemiBold);
        top.TextTrimming = TextTrimming.CharacterEllipsis;
        var details = new List<string> { r.Language.ToUpperInvariant() };
        if (!string.IsNullOrWhiteSpace(r.Title)) details.Add(r.Title!);
        details.Add(r.Downloads.ToString("N0", CultureInfo.CurrentCulture) + " downloads");
        if (r.HearingImpaired) details.Add("for the hard of hearing");
        if (r.MachineTranslated) details.Add("machine translated");
        var bottom = Ui.Text(string.Join("  ·  ", details), 12.5, Skin.SubText);
        bottom.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(top);
        stack.Children.Add(bottom);
        b.Child = stack;
        AutomationProperties.SetName(b, top.Text + ", " + bottom.Text);
        b.Click += pick;
        return b;
    }

    /// <summary>Beside the video ("Film.en.srt") so it's found next time; in the player's own folder if that's read-only.</summary>
    static string SaveSubtitle(string video, SubtitleResult r, string name, byte[] bytes)
    {
        var ext = Path.GetExtension(name);
        if (string.IsNullOrEmpty(ext) || !PlayerEngine.IsSubtitle("x" + ext)) ext = ".srt";
        var lang = new string((r.Language ?? "").Where(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-').ToArray());
        var baseName = Path.GetFileNameWithoutExtension(video) + (lang.Length > 0 ? "." + lang : "");
        foreach (var dir in new[] { Path.GetDirectoryName(video), Path.Combine(PlayerApp.DataDir, "Subtitles") })
        {
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, baseName + ext);
                for (int n = 2; File.Exists(path) && n < 100; n++) path = Path.Combine(dir, $"{baseName} ({n}){ext}");
                File.WriteAllBytes(path, bytes);
                return path;
            }
            catch { }
        }
        throw new IOException("Couldn't save the subtitle file.");
    }
}
